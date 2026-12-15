using DataEngineering.Domain;

namespace DataEngineering.Connectors.Abstractions;

/// <summary>What a retry of a load can do to a destination whose last commit outcome is unknown.</summary>
public enum DeliveryGuarantee
{
    /// <summary>The commit ledger is written in the load's transaction and read before a retry writes: a retry writes nothing twice.</summary>
    EffectivelyOnce,
    /// <summary>Writing the same load again leaves the same result (by key, or the whole table or file replaced).</summary>
    IdempotentRetry,
    /// <summary>A retry after a commit whose acknowledgement was lost writes the rows again.</summary>
    AtLeastOnce,
}

public static class DeliveryGuarantees
{
    /// <summary>
    /// The guarantee for one destination and write mode, from what the writer actually does: a fenced target keeps the
    /// commit ledger; Upsert, Replace and Recreate rewrite by key or as a whole; Append and History on an unfenced target
    /// add rows (or versions) again on a retry.
    /// </summary>
    public static DeliveryGuarantee For(IConnector? target, WriteMode mode) =>
        target is IFencedTarget { Fences: true } ? DeliveryGuarantee.EffectivelyOnce
        : mode is WriteMode.Upsert or WriteMode.Replace or WriteMode.Recreate ? DeliveryGuarantee.IdempotentRetry
        : DeliveryGuarantee.AtLeastOnce;

    public static string Describe(DeliveryGuarantee g) => g switch
    {
        DeliveryGuarantee.EffectivelyOnce => "Effectively once: a retry checks the destination's commit ledger and never loads the same rows twice.",
        DeliveryGuarantee.IdempotentRetry => "Safe to retry: loading again gives the same result.",
        _ => "At least once: if a failure happens after the destination accepted the rows, loading again would add them twice, so a failed run is not retried automatically. Check the destination, then run again.",
    };
}
