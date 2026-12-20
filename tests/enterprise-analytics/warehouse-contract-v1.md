# Warehouse publication contract v1 / dataset semantics v2

The producer is Daxora ETL. Any BI client can read the same relational tables without installing either product. This profile describes the existing JSON, not a second catalog.

## Snapshot and scope

In a consistent read transaction, read the single active manifest from the selected release schema's daxora_warehouse_publications_v1 (is_active). Exclude that control relation from analytical discovery. Never infer a business table from internal schemas, staging objects or older releases. Zero or multiple active documents require investigation. Pin publicationId and validatedAt with results. Re-read on refresh and invalidate bindings when publicationId changes. Resolve tables through the public release schema, never patch storage. Verify the actual catalog against outputColumns. Stop automatic binding on ambiguous identities, missing columns or incompatible major versions. Ignore unknown optional properties.

## Model

- Require contractVersion 1 and tables[].semantics.semanticVersion 2 for this profile. Use destinationTable and outputColumns for physical identity. Preserve sourceObject, pipelineId, pipelineVersion, packageSha256 and runId for lineage. Use semantics.businessName, description, role and grain for display and modeling.
- Resolve declaredSourceKey and relationships[].members via sourceColumns[].sourceName to physicalName. Preserve ordered composite tuples. Require the full destinationMembers list and publishedTarget for a join. The single-column shortcuts cannot represent composite keys. Check completeEvidence, orphanRows, cardinality and referenceChecks before activating a relationship. Propagate dimension filters to facts on validated many-to-one paths. Ambiguous, recursive or many-to-many paths require explicit modeling. Do not join independent facts at detail grain.
- Respect physicalType including scale, role, description, dateRole, aggregation and measureIdentity. Bind aggregationContextSources through source mappings. Keep every currency and measurementContext in scope. A null currencyCodeHint does not establish a common currency. Reject unqualified cross-currency totals. Treat None as no default rollup. CountDistinct is exact at query grain. Never sum distinct counts or snapshots.
- sourcePolicy defines alternativeTables and relatedFacts. Choose one representation per measure. For summary, match detailTable, detailGrain, timeLevel, dimensions, filterColumns and validRollups. Enforce each measure's function, rollup and limitation. If required filters or components are missing, use detail or decline. Recompute ratios from compatible components at query time. Semantic candidates confer no execution approval.
- Use loadMode, watermark, completedAt, reconciled, rowsRejected and qualityChecks for refresh context. Preserve previousPublicationId for audit. A watermark is not proof of a completed publication.

## Interoperability test

Select the same release and grouping in SQL and the client. Verify row counts, additive inputs per currency, nulls, distinct keys and reconciled parent counts. Repeat after activation and rollback, invalidating prior caches. Compare summary against independent detail grouping. A successful SQL query alone does not certify client ingestion, filter behavior or query routing.
