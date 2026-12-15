using DataEngineering.Domain;
using DataEngineering.Modeling;
using DataEngineering.Transformations;

namespace DataEngineering.Application.Modeling;

internal static class UnknownDimensionMembers
{
    public static List<GeneratedDesign> Apply(DataModel model, List<GeneratedDesign> designs,
        List<ModelRelationship> relationships, Connection destination)
    {
        var edges = relationships.Where(r => r.Status == RelationshipStatus.Accepted).ToList();
        if (edges.Count == 0) return designs;
        if (!destination.CanRead) throw new ValidationException("Resolving unknown members needs a readable warehouse connection.");
        var tables = designs.Where(d => !d.Aggregate).ToDictionary(d => d.Entity.Id);
        if (edges.Any(r => !tables.ContainsKey(r.FromEntityId) || !tables.ContainsKey(r.ToEntityId)))
            throw new ValidationException("Keep the referenced dimensions as separate tables when resolving unknown members.");
        if (RelationshipTopology.Analyze(model.Entities, edges).HasCycle)
            throw new ValidationException("Review cyclic dimension dependencies before resolving unknown members.");
        var order = RelationshipTopology.LoadOrder(model.Entities, edges);
        var keys = new Dictionary<Guid, string>();
        foreach (var id in edges.Select(r => r.ToEntityId).Distinct())
        {
            var parent = tables[id];
            var pipeline = parent.Design;
            if (parent.Entity.Role == EntityRole.Fact || parent.Entity.KeepHistory || pipeline.LoadMode != LoadMode.Full)
                throw new ValidationException("Unknown members require a current, full-read dimension.");
            var natural = pipeline.WarehouseSemantics!.DeclaredSourceKey;
            var included = pipeline.Columns.Where(c => c.Include).ToList();
            if (natural.Count == 0 || natural.Any(k => !included.Any(c => c.SourceName == k)))
                throw new ValidationException($"Include the complete declared natural key for {parent.Entity.FriendlyName}.");
            var used = PipelineOutputNames(pipeline);
            var key = TypeInference.SuggestTargetName("Warehouse_Member_Key", used);
            keys[id] = key;
            pipeline.Steps.Add(new()
            {
                Kind = StepKind.DimensionMember,
                Name = "Generate dimension member and unknown row",
                Columns = natural.Select(n => included.Single(c => c.SourceName == n).TargetName).ToList(),
                OutputColumn = key
            });
            pipeline.Target.KeyColumns = [key];
            // A full rebuild removes stale natural keys and guarantees a single reserved member.
            pipeline.Target.WriteMode = WriteMode.Replace;
            pipeline.QualityRules.Add(new() { Kind = QualityRuleKind.Unique, Name = "Unique warehouse member", Columns = [key], Severity = QualitySeverity.Fail });
        }
        foreach (var design in designs)
        {
            var pipeline = design.Design;
            var used = PipelineOutputNames(pipeline);
            foreach (var edge in edges.Where(r => r.FromEntityId == design.Entity.Id))
            {
                var parent = tables[edge.ToEntityId];
                var parentKey = keys[edge.ToEntityId];
                IReadOnlyList<ForeignKeyMember> members = edge.JoinColumns.Count > 0 ? edge.JoinColumns : [new(edge.FromColumn, edge.ToColumn)];
                var pairs = new List<KeyPair>();
                var otherCols = new List<ForeignColumn>();
                foreach (var member in members)
                {
                    var left = pipeline.Columns.Single(c => c.Include && c.SourceName == member.Source);
                    var right = parent.Design.Columns.Single(c => c.Include && c.SourceName == member.Target);
                    pairs.Add(new(left.TargetName, right.TargetName));
                    otherCols.Add(new(right.TargetName, right.TargetType));
                }
                otherCols.Add(new(parentKey, ColumnType.Text(64)));
                var resolved = TypeInference.SuggestTargetName(parent.Entity.FriendlyName + "_Member_Key", used);
                var path = DataEngineering.Connectors.Abstractions.ConnectorExtensions.JoinObjectPath(parent.Design.Target.Schema, parent.Design.Target.Table);
                pipeline.Steps.InsertRange(0, [
                    new() { Kind=StepKind.Lookup, Name="Resolve "+parent.Entity.FriendlyName, Keys=pairs, RequireUniqueLookup=true,
                        Other=new() { ConnectionId=destination.Id, ConnectionName=destination.Name, ConnectorKey=destination.ConnectorKey,
                            ObjectPath=path,Columns=otherCols }, BringColumns=[new(parentKey,ColumnType.Text(64),resolved)] },
                    new() { Kind=StepKind.NullHandling, Name="Use the unknown "+parent.Entity.FriendlyName+" member",
                        Columns=[resolved],NullAction=NullAction.Replace,NullValue=StepDefinition.UnknownMember }
                ]);
                if (design.Aggregate) pipeline.Steps.Single(s => s.Kind == StepKind.Aggregate).Columns.Add(resolved);
                var semantics = pipeline.WarehouseSemantics!;
                pipeline.WarehouseSemantics = semantics with
                {
                    Relationships = semantics.Relationships.Select(r => r.TargetSource == parent.Entity.ObjectPath && r.Members.SequenceEqual(members)
                        ? r with { PublishedTarget = path, PublishedForeignKey = resolved, PublishedTargetKey = parentKey } : r).ToList()
                };
            }
        }
        return designs.OrderBy(d => order[d.Entity.Id]).ThenBy(d => d.Aggregate).ToList();
    }

    private static HashSet<string> PipelineOutputNames(PipelineDefinition pipeline) =>
        Pipelines.PipelineAppService.AnalyzeFlow(pipeline).Final.Select(c => c.Name)
            .Concat(pipeline.Columns.Where(c => c.Include).Select(c => c.TargetName)).ToHashSet(StringComparer.OrdinalIgnoreCase);
}
