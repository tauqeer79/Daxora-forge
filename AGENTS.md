# Backend architecture

Before adding or replacing an algorithm, inspect existing .NET providers and maintained libraries. Consider an external engine when it materially improves capability. Record the alternatives, license, maintenance, vulnerability review, deployment footprint, accuracy, memory and performance evidence in docs/LIBRARY-ADOPTION.md.

Keep provider types behind connector, profiling or modeling adapters. Feed deterministic evidence into shared domain contracts. Treat inferred relationships and business grain as proposals. Validate joins, keys and aggregates before applying a warehouse plan. Preserve ordered composite keys throughout a plan.

Compare old and new behavior on representative and adverse fixtures before changing defaults. Retain a tested rollback path for significant replacements. Apply these rules to backend changes independently of the UI framework.
