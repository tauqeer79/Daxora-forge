# Daxora ETL Python harness. Runs a Python step or notebook cells in a separate process.
# Usage: python -I harness.py <mode: check|step|notebook> <job.json> <result path>
# Guards (best effort, not a security boundary; run agents under a low-privilege account):
#   - the code is parsed first: only allowed modules may be imported; eval/exec/open/__import__/getattr and
#     double-underscore attributes are refused;
#   - network connections are refused and files can be opened only inside the step's own work folder;
#   - memory is capped where the operating system allows it (Linux/macOS); the caller enforces the time limit.
import ast, builtins, contextlib, datetime, decimal, io, json, math, os, sys, traceback, types

FORBIDDEN = {"eval", "exec", "compile", "open", "__import__", "globals", "locals", "vars", "getattr", "setattr",
             "delattr", "input", "breakpoint", "memoryview", "help", "exit", "quit", "__builtins__", "__loader__", "__spec__"}

DANGEROUS = {"os", "sys", "subprocess", "socket", "shutil", "ctypes", "importlib", "builtins", "io", "posix", "nt", "pathlib",
             "multiprocessing", "threading", "_thread", "signal", "resource", "pickle", "marshal", "types", "gc", "inspect"}


def check(code, allowed, libs, where):
    errors = []
    try:
        tree = ast.parse(code, filename=where)
    except SyntaxError as e:
        return [f"{where} line {e.lineno}: {e.msg}"]
    for n in ast.walk(tree):
        if isinstance(n, ast.Import):
            for a in n.names:
                top = a.name.split(".")[0]
                if top not in allowed and top not in libs:
                    errors.append(f"{where} line {n.lineno}: import of '{a.name}' is not allowed (allowed: {', '.join(sorted(allowed))}{', library modules' if libs else ''})")
        elif isinstance(n, ast.ImportFrom):
            top = (n.module or "").split(".")[0]
            if n.level or (top not in allowed and top not in libs):
                errors.append(f"{where} line {n.lineno}: import from '{n.module or '.'}' is not allowed")
        elif isinstance(n, ast.Name) and n.id in FORBIDDEN:
            errors.append(f"{where} line {n.lineno}: '{n.id}' is not allowed in Python steps")
        elif isinstance(n, ast.Attribute) and n.attr.startswith("__"):
            errors.append(f"{where} line {n.lineno}: double-underscore attributes ('{n.attr}') are not allowed")
    return errors


def guard(workdir, memory_mb):
    import socket

    def no_network(*a, **k):
        raise PermissionError("network access is not allowed in Python steps")
    socket.socket.connect = no_network
    socket.socket.connect_ex = no_network
    socket.create_connection = no_network
    socket.getaddrinfo = no_network
    real_open = builtins.open
    root = os.path.realpath(workdir)

    def guarded_open(file, *a, **k):
        if isinstance(file, int):
            return real_open(file, *a, **k)
        p = os.path.realpath(os.fspath(file))
        if not (p == root or p.startswith(root + os.sep)):
            raise PermissionError("Python steps may only open files in their own work folder")
        return real_open(file, *a, **k)
    builtins.open = guarded_open
    io.open = guarded_open
    if memory_mb:
        try:
            import resource
            limit = int(memory_mb) * 1024 * 1024
            resource.setrlimit(resource.RLIMIT_AS, (limit, limit))
        except Exception:
            pass


def safe_builtins(allowed, library):
    b = {k: v for k, v in builtins.__dict__.items() if k not in FORBIDDEN}
    real_import = builtins.__import__

    def checked_import(name, globals=None, locals=None, fromlist=(), level=0):
        top = name.split(".")[0]
        caller = (globals or {}).get("__name__", "") if isinstance(globals, dict) else ""
        if caller not in ("dataforge_step", "dataforge_notebook") and caller not in library:
            # Imports made inside pandas/numpy/the standard library (lazy C-level imports such as strftime -> time).
            return real_import(name, globals, locals, fromlist, level)
        if not level and top in sys.modules and top not in allowed and top not in library and top not in DANGEROUS and not fromlist:
            # C-level lazy imports (e.g. strftime -> time) run in the user's frame; the code check already refused explicit ones.
            return real_import(name, globals, locals, fromlist, level)
        if level or (top not in allowed and top not in library):
            raise ImportError(f"import of '{name}' is not allowed")
        if top in library and top not in sys.modules:
            # Library modules are built on first import, so they may import each other in any order.
            mod = types.ModuleType(top)
            mod.__dict__["__builtins__"] = b
            sys.modules[top] = mod
            try:
                exec(compile(library[top], f"{top}.py", "exec"), mod.__dict__)
            except BaseException:
                del sys.modules[top]
                raise
        return real_import(name, globals, locals, fromlist, level)
    b["__import__"] = checked_import
    return b


# ------------------------------------------------------------------ values in and out

def parse_value(v, t):
    if v is None:
        return None
    if t in ("Date", "DateTime", "DateTimeOffset"):
        try:
            return datetime.datetime.fromisoformat(v)
        except Exception:
            return None
    if t == "Decimal":
        return decimal.Decimal(v)
    return v


def to_frame(columns, rows, use_pandas):
    names = [c["name"] for c in columns]
    if not use_pandas:
        return [{n: parse_value(r[i], columns[i]["type"]) for i, n in enumerate(names)} for r in rows]
    import pandas as pd
    df = pd.DataFrame(rows, columns=names)
    for c in columns:
        n, t = c["name"], c["type"]
        if t in ("Date", "DateTime", "DateTimeOffset"):
            df[n] = pd.to_datetime(df[n], errors="coerce", utc=(t == "DateTimeOffset"))
        elif t in ("Int32", "Int64"):
            df[n] = pd.array(df[n], dtype="Int64")
        elif t in ("Decimal", "Double"):
            df[n] = pd.to_numeric(df[n], errors="coerce").astype("float64")
        elif t == "Boolean":
            df[n] = pd.array(df[n], dtype="boolean")
        else:
            df[n] = df[n].astype("object")
    return df


def plain(v):
    if v is None:
        return None
    try:
        import numpy as np
        if isinstance(v, np.generic):
            v = v.item()
    except Exception:
        pass
    try:
        import pandas as pd
        if v is pd.NA or v is pd.NaT:
            return None
        if isinstance(v, pd.Timestamp):
            return v.isoformat()
    except Exception:
        pass
    if isinstance(v, float) and (math.isnan(v) or math.isinf(v)):
        return None
    if isinstance(v, (datetime.datetime, datetime.date)):
        return v.isoformat()
    if isinstance(v, decimal.Decimal):
        return str(v)
    if isinstance(v, (bool, int, float, str)):
        return v
    return str(v)


def records(result, names, where):
    """Rows of the result as lists in the order of names (DataFrame, list of dicts or iterable of dicts)."""
    try:
        import pandas as pd
        if isinstance(result, pd.DataFrame):
            missing = [n for n in names if n not in result.columns]
            if missing:
                raise ValueError(f"{where} did not return column(s): {', '.join(missing)} (it has: {', '.join(map(str, result.columns))})")
            sub = result[names]
            return [[plain(v) for v in row] for row in sub.itertuples(index=False, name=None)]
    except ImportError:
        pass
    out = []
    for r in result:
        if not isinstance(r, dict):
            raise ValueError(f"{where} must return a DataFrame or rows as dictionaries")
        missing = [n for n in names if n not in r]
        if missing:
            raise ValueError(f"{where} did not return column(s): {', '.join(missing)}")
        out.append([plain(r[n]) for n in names])
    return out


def table(value, limit=100):
    try:
        import pandas as pd
        if isinstance(value, pd.Series):
            value = value.to_frame()
        if isinstance(value, pd.DataFrame):
            # Labels such as describe()'s count/mean/max are part of the answer: show a meaningful index as a column.
            if value.index.name is not None or value.index.nlevels > 1 or not pd.api.types.is_integer_dtype(value.index.dtype):
                value = value.reset_index()
            cols = [str(c) for c in value.columns]
            rows = [[plain(v) for v in r] for r in value.head(limit).itertuples(index=False, name=None)]
            return {"type": "table", "columns": cols, "rows": rows, "total": int(len(value))}
    except ImportError:
        pass
    if isinstance(value, list) and value and all(isinstance(r, dict) for r in value):
        cols = list(dict.fromkeys(k for r in value for k in r))
        return {"type": "table", "columns": cols, "rows": [[plain(r.get(c)) for c in cols] for r in value[:limit]], "total": len(value)}
    text = repr(value)
    return {"type": "text", "text": text[:20000]}


def frame_schema(value):
    try:
        import pandas as pd
        if isinstance(value, pd.DataFrame):
            return [{"name": str(c), "dtype": str(t)} for c, t in value.dtypes.items()]
    except ImportError:
        pass
    if isinstance(value, list) and value and isinstance(value[0], dict):
        return [{"name": k, "dtype": type(v).__name__} for k, v in value[0].items()]
    return None


# ------------------------------------------------------------------ main

def main():
    mode, job_path, result_path = sys.argv[1], sys.argv[2], sys.argv[3]
    with open(job_path, encoding="utf-8") as f:
        job = json.load(f)
    allowed = set(job.get("allowed", []))
    library = job.get("library", {})
    libs = set(library.keys())
    errors = []
    for name, code in library.items():
        errors += check(code, allowed, libs, f"{name}.py")
    if mode == "notebook":
        for i, cell in enumerate(job["cells"]):
            errors += check(cell, allowed, libs, f"cell {i + 1}")
    else:
        errors += check(job["code"], allowed, libs, "step")
    if mode == "check" or errors:
        with open(result_path, "w", encoding="utf-8") as f:
            json.dump({"ok": not errors, "errors": errors}, f)
        return
    use_pandas = job.get("pandas", True)
    if use_pandas:
        import pandas  # noqa: F401  (loaded before the guards, so its own imports work)
    with open(job["input"], encoding="utf-8") as f:
        header = json.loads(f.readline())
        rows = [json.loads(line) for line in f if line.strip()]
    guard(job["workdir"], job.get("memoryMb", 0))
    sb = safe_builtins(allowed, library)
    data = to_frame(header["columns"], rows, use_pandas)

    if mode == "step":
        ns = {"__builtins__": sb, "__name__": "dataforge_step"}
        exec(compile(job["code"], "step", "exec"), ns)
        fn = ns.get("transform")
        if not callable(fn):
            raise ValueError("define a function transform(df) that returns the rows")
        result = fn(data)
        out = records(result, job["outputs"], "transform()")
        with open(result_path, "w", encoding="utf-8") as f:
            for r in out:
                f.write(json.dumps(r) + "\n")
        return

    # notebook: cells share one namespace; the value of a last expression is shown, like Jupyter.
    ns = {"__builtins__": sb, "__name__": "dataforge_notebook", "df": data}
    if use_pandas:
        ns["pd"] = sys.modules["pandas"]
    results = []
    for i, cell in enumerate(job["cells"]):
        out = io.StringIO()
        entry = {"stdout": "", "result": None, "error": None, "frame": None}
        try:
            tree = ast.parse(cell, filename=f"cell {i + 1}")
            last = tree.body.pop() if tree.body and isinstance(tree.body[-1], ast.Expr) else None
            with contextlib.redirect_stdout(out):
                exec(compile(tree, f"cell {i + 1}", "exec"), ns)
                if last is not None:
                    value = eval(compile(ast.Expression(last.value), f"cell {i + 1}", "eval"), ns)
                    if value is not None:
                        entry["result"] = table(value)
        except Exception as e:
            tb = traceback.format_exception(type(e), e, e.__traceback__)
            entry["error"] = "".join(line for line in tb if "harness.py" not in line)[-4000:]
        entry["stdout"] = out.getvalue()[-20000:]
        entry["frame"] = frame_schema(ns.get("df"))
        results.append(entry)
        if entry["error"]:
            break
    with open(result_path, "w", encoding="utf-8") as f:
        json.dump({"ok": True, "cells": results}, f)


if __name__ == "__main__":
    try:
        main()
    except Exception as e:
        msg = "".join(traceback.format_exception_only(type(e), e)).strip()
        tb = traceback.extract_tb(e.__traceback__)
        where = next((f"{fr.filename} line {fr.lineno}" for fr in reversed(tb) if fr.filename in ("step",) or fr.filename.startswith("lib_") or fr.filename.startswith("cell")), None)
        sys.stderr.write((f"{where}: " if where else "") + msg)
        sys.exit(3)
