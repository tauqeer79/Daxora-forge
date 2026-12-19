# Daxora ETL acceptance contract v2

## Scope

ETL publishes trustworthy physical data, not dashboard behavior. Insights owns filter context, dynamic measures, KPIs, conversation, visualization and forecasting. A consumer may use ETL suggestions after validating its own capabilities and field mappings. Never assume automatic routing or support for a calculation.

## Acceptance method

Freeze an independent source oracle and declared intended usage before analysis. Record expected and actual items, incorrect, missed and ambiguous cases, and evidence by source. Score each applicable dimension below as correct items divided by expected items. Use the equally weighted mean across the ten dimensions per dataset, then average datasets. Exclude only independently predeclared inapplicable items. Missing evidence is unverified and prevents an acceptance claim. Report precision and recall separately for inferred relationships. Use fresh datasets after tuning. Retain historical scores under their original rubric.

1. Cleaning. Preserve valid repeat transactions, keys and amounts. Check every approved correction against actual values.
2. Relationships. Match directed key sets, composite order, coverage, cardinality and orphan policy. Require both precision and recall.
3. Grain. Identify the actual transaction, header, detail or entity-time grain and preserve uniqueness.
4. Naming. Check meaningful labels for tables and fields and reversible mappings to source names.
5. Types. Inspect physical precision, scale, nullability, dates, identifiers and conversion rejects.
6. Roles. Compare facts, dimensions, bridges, snapshots and shared references to the oracle.
7. Structure. Check the selected output mode, dependencies, completeness, serving objects and absence of unintended fan-out.
8. Aggregation. Check benefit, group cardinality, context separation, additive components, snapshot dates and suitability for intended use. Detail alone can be correct.
9. Incremental behavior. Compare changed payload, inventory, deletes, tied markers, lateness, correction and retry against a full reference. Full refresh is correct where trustworthy change evidence is absent.
10. Semantic readiness. Resolve business roles, lineage, grain, currency, unit, date, relationship and roll-up restrictions from exported metadata. Check optional candidates as definitions. Test dashboard consumption independently when authorized.

## Release gates

Target at least 90% across the complete independent scorecard and at least 90% relationship recall. Reject critical data loss, incorrect accepted links, cross-currency totals, double counting, unauthorized exposure and premature watermarks regardless of score. No summary-only release without explicit acknowledgement. A missing physical KPI is not a failure unless requested or required for an approved performance plan.

For explicitly requested calculations independently validate components and grouped results including NULLs, zero denominators, duplicate keys, weighted roll-ups, calendar boundaries and snapshot ties. Never add overlapping distinct counts or sum rates. A missing or incorrect approved output fails its own acceptance gate.

Measure initial load, recent extraction, historical reconciliation, staging, affected groups and dashboard reads separately on the same data. Record versions, plans, resource use and rollback. Verify both detail and summary queries at dashboard filter grain. Do not skip partitions without reliable change evidence.
