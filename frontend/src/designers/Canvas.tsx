import { useEffect, useMemo, useRef, useState } from "react";
import dagre from "@dagrejs/dagre";
import {
  Background,
  Controls,
  MarkerType,
  MiniMap,
  Position,
  ReactFlow,
  useNodesState,
  type Node,
  type Edge,
  type ReactFlowInstance,
  type Connection,
} from "@xyflow/react";
import "@xyflow/react/dist/style.css";
import "./designer.css";

export type Card = { id: string; title: string; detail: string; kind: string };
export type Link = {
  id: string;
  source: string;
  target: string;
  label?: string;
};
type Props = {
  cards: Card[];
  links: Link[];
  selected: string;
  onSelect: (id: string) => void;
  onEdge?: (id: string) => void;
  onConnect?: (connection: Connection) => void;
  offsets?: Record<string, { x: number; y: number }>;
  onMove?: (id: string, dx: number, dy: number) => void;
  onReset?: () => void;
};
export function Canvas({
  cards,
  links,
  selected,
  onSelect,
  onEdge,
  onConnect,
  offsets,
  onMove,
  onReset,
}: Props) {
  const [search, setSearch] = useState("");
  const [layoutVersion, layoutAgain] = useState(0);
  const [client, setClient] = useState<ReactFlowInstance<Node, Edge>>();
  const ref = useRef<HTMLDivElement>(null);
  const positions = useRef(new Map<string, { x: number; y: number }>());
  const topology = JSON.stringify([
    cards.map((c) => c.id),
    links.map((e) => [e.source, e.target]),
  ]);
  const layout = useMemo(() => {
    const [ids, pairs] = JSON.parse(topology) as [string[], [string, string][]];
    const graph = new dagre.graphlib.Graph()
      .setGraph({ rankdir: "LR", ranksep: 110, nodesep: 40 })
      .setDefaultEdgeLabel(() => ({}));
    ids.forEach((id) => graph.setNode(id, { width: 220, height: 74 }));
    pairs.forEach(([from, to]) => {
      if (graph.hasNode(from) && graph.hasNode(to)) graph.setEdge(from, to);
    });
    dagre.layout(graph);
    return new Map(
      ids.map((id) => [
        id,
        { x: graph.node(id).x - 110, y: graph.node(id).y - 37 },
      ]),
    );
  }, [topology, layoutVersion]);
  const [nodes, setNodes, onNodesChange] = useNodesState<Node>([]);
  const original = (id: string) => {
    const p = layout.get(id) ?? { x: 0, y: 0 },
      d = offsets?.[id];
    return { x: p.x + (d?.x ?? 0), y: p.y + (d?.y ?? 0) };
  };
  useEffect(() => {
    setNodes(
      cards.map((c) => ({
        id: c.id,
        position: positions.current.get(c.id) ?? original(c.id),
        data: {
          label: (
            <>
              <small>{c.kind}</small>
              <b>{c.title}</b>
              <span>{c.detail}</span>
            </>
          ),
        },
        className:
          "designer-node " +
          (c.kind === "Fact" ? "fact" : "") +
          (c.id === selected ? " focused" : ""),
        targetPosition: Position.Left,
        sourcePosition: Position.Right,
      })),
    );
  }, [layout, cards, selected, setNodes, offsets]);
  const edges: Edge[] = links.map((e) => ({
    ...e,
    markerEnd: { type: MarkerType.ArrowClosed },
    labelStyle: { fontSize: 10 },
    interactionWidth: 20,
  }));
  function focus(id: string) {
    onSelect(id);
    const pos = positions.current.get(id) ?? original(id);
    if (pos)
      void client?.setCenter(pos.x + 110, pos.y + 37, {
        zoom: 1,
        duration: 150,
      });
  }
  return (
    <div ref={ref} className="designer-canvas">
      <div className="toolbar">
        <input
          aria-label="Find a diagram node"
          type="search"
          placeholder="Find a node"
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        {search && (
          <select
            aria-label="Matching nodes"
            value=""
            onChange={(e) => focus(e.target.value)}
          >
            <option value="">Choose a match</option>
            {cards
              .filter((c) =>
                (c.title + " " + c.detail)
                  .toLowerCase()
                  .includes(search.toLowerCase()),
              )
              .map((c) => (
                <option key={c.id} value={c.id}>
                  {c.title}
                </option>
              ))}
          </select>
        )}
        <button
          onClick={() => {
            positions.current.clear();
            onReset?.();
            layoutAgain((x) => x + 1);
            requestAnimationFrame(
              () => void client?.fitView({ duration: 150 }),
            );
          }}
        >
          Auto layout
        </button>
        <button
          onClick={() => {
            if (document.fullscreenElement) void document.exitFullscreen();
            else void ref.current?.requestFullscreen();
          }}
        >
          Full screen
        </button>
      </div>
      <div className="designer-flow">
        <ReactFlow
          nodes={nodes}
          edges={edges}
          onInit={setClient}
          fitView
          onNodesChange={onNodesChange}
          onNodeClick={(_, n) => onSelect(n.id)}
          onEdgeClick={(_, e) => onEdge?.(e.id)}
          onConnect={onConnect}
          nodesConnectable={!!onConnect}
          onNodeDragStop={(_, n) => {
            const previous = positions.current.get(n.id) ?? original(n.id);
            positions.current.set(n.id, n.position);
            onMove?.(
              n.id,
              n.position.x - previous.x,
              n.position.y - previous.y,
            );
          }}
          deleteKeyCode={null}
        >
          <Background />
          <Controls />
          <MiniMap pannable zoomable />
        </ReactFlow>
      </div>
    </div>
  );
}
