# Live warehouse model comparison

The synthetic benchmarks were run on 15 December 2026. The candidate configuration and source evidence are documented in the PDF report. The user-scoped provider catalog includes more IDs than were tested. Only a completion receipt demonstrates that a particular ID answered.

## Reproduce the scoring

From the repository root, run python tools/score_warehouse_llms.py to score the retained replies without contacting a provider. The scorer uses Python's SQLite library to execute read-only SQL against fresh copies of the original and changed fixtures. Numeric counterexamples, schema failures, unavailable outputs and false recommendations remain in the evidence.

To run live screening, configure the authorized OPENROUTER_API_KEY in the process environment and use python tools/benchmark_warehouse_llms.py --model MODEL_ID. Run tools/benchmark_warehouse_holdout.py --model MODEL_ID for the initial free-response cases. Add --expansion for the extended cases. Each command replaces that selection's evidence files; use a separate checkout for a new campaign. The screening and hold-out completion budgets were 2,400 and 2,600 tokens. Temperature was zero. The provider controlled its default reasoning effort and underlying serving route.

## Application tests

Use only a disposable PostgreSQL cluster. Set ordinary PGHOST, PGPORT, PGUSER and PGPASSWORD settings with createdb and psql on PATH. tools/prepare_warehouse_llm_fixtures.py prints the private synthetic database name. Set DAXORA_MODEL_BENCH_DATABASE to this name, DAXORA_PHASE2_PG_PORT to the local test port, LLM_EVAL_MODEL to the chosen ID, and LLM_EVAL_OUT to an empty output directory. The application test uses the local daxora PostgreSQL fixture user. Run the Release test executable with TEST_FILTER set to live synthetic warehouse model comparison. The test saves a protected model profile through SettingsAppService and calls the real provider through the governed gateway. Sample values are disabled.

The application-*.json files are distinct Oracle guided-planner evaluations. The analyzer-*.json files at the top level are the initial native analyzer results. The integrated folder contains the selected-profile runs with business context and complete catalog keys. The final folder records the shipping primary with aggregate-scope validation. No model output in this archive was used to deploy a change to an enterprise warehouse.

## Administration

In Admin > LLM Settings, create or select an approved OpenAI-compatible connection using the OpenRouter HTTPS endpoint and anthropic/claude-sonnet-5.5. Choose that named connection under Warehouse recommendation connection and save it. Choosing Default restores the original model-selection path. The enterprise GovAI configuration was not repointed. A profile's gateway credential belongs only in the application's protected settings.
DGX served Qwen/Qwen3.8-27B-FP8 anonymously using only public or synthetic evidence. The 22 DGX receipts do not report a monetary price. Cost totals in the machine-readable scores sum the reported charges only.
