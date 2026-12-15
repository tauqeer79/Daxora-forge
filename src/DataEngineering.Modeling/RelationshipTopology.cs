using DataEngineering.Domain;
using QuikGraph;
using QuikGraph.Algorithms;
using QuikGraph.Algorithms.ConnectedComponents;

namespace DataEngineering.Modeling;

public sealed record RelationshipTopology(IReadOnlyList<IReadOnlyList<Guid>> Groups, bool HasCycle)
{
    public static Dictionary<Guid, int> LoadOrder(IReadOnlyList<ModelEntity> entities, IEnumerable<ModelRelationship> relationships)
    {
        var graph = new AdjacencyGraph<Guid, Edge<Guid>>();
        graph.AddVertexRange(entities.Select(e => e.Id));
        graph.AddEdgeRange(relationships.Select(r => new Edge<Guid>(r.ToEntityId, r.FromEntityId)));
        return graph.TopologicalSort().Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
    }

    public static RelationshipTopology Analyze(IReadOnlyList<ModelEntity> entities, IEnumerable<ModelRelationship> relationships)
    {
        var graph = new AdjacencyGraph<Guid, Edge<Guid>>();
        graph.AddVertexRange(entities.Select(e => e.Id));
        foreach (var r in relationships.Where(r => r.Status != RelationshipStatus.Rejected))
            if (graph.ContainsVertex(r.FromEntityId) && graph.ContainsVertex(r.ToEntityId))
                graph.AddEdge(new Edge<Guid>(r.FromEntityId, r.ToEntityId));

        var weak = new WeaklyConnectedComponentsAlgorithm<Guid, Edge<Guid>>(graph);
        weak.Compute();
        var strong = new StronglyConnectedComponentsAlgorithm<Guid, Edge<Guid>>(graph);
        strong.Compute();
        var groups = entities.GroupBy(e => weak.Components[e.Id])
            .Select(g => (IReadOnlyList<Guid>)g.Select(e => e.Id).ToArray()).ToArray();
        var cyclic = strong.Components.Values.Distinct().Count() < graph.VertexCount
            || graph.Edges.Any(e => e.Source == e.Target);
        return new(groups, cyclic);
    }
}
