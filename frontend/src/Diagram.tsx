import { useMemo, useEffect } from "react";
import {
  ReactFlow,
  Background,
  Controls,
  MiniMap,
  useNodesState,
  MarkerType,
  type Node,
  type Edge,
} from "@xyflow/react";
import dagre from "@dagrejs/dagre";
import "@xyflow/react/dist/style.css";
export function Diagram({
  items,
  links,
  onSelect,
}: {
  items: { id: string; title: string; kind: string }[];
  links: { from: string; to: string; label?: string }[];
  onSelect: (id: string) => void;
}) {
  const layout = useMemo(() => {
    const g = new dagre.graphlib.Graph()
      .setGraph({ rankdir: "LR", nodesep: 50, ranksep: 100 })
      .setDefaultEdgeLabel(() => ({}));
    items.forEach((i) => g.setNode(i.id, { width: 190, height: 64 }));
    const edges: Edge[] = [];
    links.forEach((l, n) => {
      if (g.hasNode(l.from) && g.hasNode(l.to)) {
        g.setEdge(l.from, l.to);
        edges.push({
          id: String(n),
          source: l.from,
          target: l.to,
          label: l.label,
          markerEnd: { type: MarkerType.ArrowClosed },
        });
      }
    });
    dagre.layout(g);
    const nodes: Node[] = items.map((i) => ({
      id: i.id,
      position: { x: g.node(i.id).x - 95, y: g.node(i.id).y - 32 },
      data: {
        label: (
          <>
            <small>{i.kind}</small>
            <strong>{i.title}</strong>
          </>
        ),
      },
      className: i.kind === "Fact" ? "fact" : "dimension",
    }));
    return { nodes, edges };
  }, [items, links]);
  const [nodes, setNodes, onNodesChange] = useNodesState(layout.nodes);
  useEffect(() => setNodes(layout.nodes), [layout, setNodes]);
  return (
    <div className="diagram">
      <ReactFlow
        fitView
        nodes={nodes}
        edges={layout.edges}
        onNodesChange={onNodesChange}
        onNodeClick={(_, n) => onSelect(n.id)}
        nodesConnectable={false}
      >
        <Background />
        <Controls />
        <MiniMap pannable zoomable />
      </ReactFlow>
    </div>
  );
}
