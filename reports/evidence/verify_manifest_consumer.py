"""Validate published manifest column mappings and join fan-out in restored PostgreSQL warehouses."""
import json
import subprocess
from pathlib import Path

evidence = Path(__file__).resolve().parent

def load(path):
    data = path.read_bytes()
    return json.loads(data.decode("utf-16" if data.startswith(b"\xff\xfe") else "utf-8-sig"))

def quote(name):
    return '"' + name.replace('"', '""') + '"'

def query(database, sql):
    return subprocess.check_output(
        ["psql", "-X", "-A", "-t", "-v", "ON_ERROR_STOP=1", "-d", database, "-c", sql],
        text=True, encoding="utf-8").strip()

observations = []
for catalog, verification in [("warehouse", "restore-verification.json"),
                              ("native-sources", "restore-native-verification.json")]:
    database = load(evidence / verification)["Database"]
    for folder in sorted((evidence / catalog).iterdir()):
        if not folder.is_dir():
            continue
        manifest_file = next(path for path in sorted(folder.glob("*.json"))
                             if isinstance((doc := load(path)), dict) and "Manifests" in doc)
        latest = {}
        for manifest in sorted(load(manifest_file)["Manifests"], key=lambda item: item["CompletedAt"]):
            latest[(manifest["DestinationSchema"], manifest["DestinationTable"])] = manifest
        for (schema, table), manifest in latest.items():
            source = quote(schema) + "." + quote(table)
            names = [column["Name"] for column in manifest["OutputColumns"]]
            projected = ",".join(quote(name) for name in names)
            # Let PostgreSQL resolve every identifier exactly as a BI client would.
            query(database, f"SELECT {projected} FROM {source} LIMIT 0")
            rows = int(query(database, f"SELECT count(*) FROM {source}"))
            joins = []
            untested = []
            for edge in manifest["Semantics"]["Relationships"]:
                pairs = edge.get("DestinationMembers", [])
                target = edge.get("PublishedTarget")
                if not pairs or not target or edge.get("Cardinality") not in ("ManyToOne", "OneToOne"):
                    untested.append({'Target': target, 'Reason':'No mapped to-one relationship'})
                    continue
                other = next(((s,t) for s,t in latest if s + "." + t == target), None)
                if other is None:
                    untested.append({'Target': target, 'Reason':'Target outside exported manifest set'})
                    continue
                destination = ".".join(map(quote, other))
                on = " AND ".join(f"s.{quote(p['Source'])}=d.{quote(p['Target'])}" for p in pairs)
                target_key = quote(pairs[0]["Target"])
                incomplete = " OR ".join(f"s.{quote(p['Source'])} IS NULL" for p in pairs)
                count, unjoined, null_keys = map(int, query(database, f"SELECT count(*), count(*) FILTER (WHERE d.{target_key} IS NULL), count(*) FILTER (WHERE {incomplete}) FROM {source} s LEFT JOIN {destination} d ON {on}").split("|"))
                if rows != count:
                    raise ValueError(f"Join multiplied rows for {folder.name}.{table} and {target}: {rows} -> {count}")
                joins.append({"Target":target,"Members":pairs,"JoinedRows":count,"UnmatchedOrNullRows":unjoined,"NullKeyRows":null_keys,"OrphanRows":unjoined-null_keys})
            observations.append({"Domain":folder.name,"Table":table,"PhysicalColumns":len(names),
                                 "Rows":rows,"Role":manifest["Semantics"]["Role"],"Joins":joins,"UntestedRelationships":untested})
(evidence / "external-manifest-verification.json").write_text(json.dumps(observations, indent=2),encoding="utf-8")
print(f"{len(observations)} tables, {sum(x['PhysicalColumns'] for x in observations)} physical column projections, {sum(len(x['Joins']) for x in observations)} joins")
