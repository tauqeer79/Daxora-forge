import "./localization";
import { t } from "../i18n";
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

export type Card = {
  id: string;
  title: string;
  detail: string;
  kind: string;
  columns?: string[];
};
export type Link = {
  id: string;
  source: string;
  target: string;
  label?: string;
  status?: string;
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
  onDropStep?: (kind: number, node?: string) => void;
  storageKey?: string;
  inspectorOpen?: boolean;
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
  storageKey,
  inspectorOpen,
  onDropStep,
}: Props) {
  const [search, setSearch] = useState("");
  const [layoutVersion, layoutAgain] = useState(0);
  const [client, setClient] = useState<ReactFlowInstance<Node, Edge>>();
  const ref = useRef<HTMLDivElement>(null);
  const [expanded, expand] = useState(false);
  const positions = useRef(new Map<string, { x: number; y: number }>());
  useEffect(() => {
    positions.current.clear();
    if (storageKey) {
      try {
        const parsed = JSON.parse(localStorage.getItem(storageKey) ?? "{}");
        for (const [key, point] of Object.entries(parsed)) {
          const p = point as { x: number; y: number };
          if (p && Number.isFinite(p.x) && Number.isFinite(p.y))
            positions.current.set(key, p);
        }
      } catch {
        /* Browser storage is optional. */
      }
    }
    layoutAgain((n) => n + 1);
  }, [storageKey]);
  function persist() {
    if (storageKey) {
      try {
        localStorage.setItem(
          storageKey,
          JSON.stringify(Object.fromEntries(positions.current)),
        );
      } catch {
        /* Storage may be disabled. */
      }
    }
  }
  const compact =
    typeof window !== "undefined" &&
    window.matchMedia("(max-width: 650px)").matches;
  const heights = new Map(
    cards.map((c) => [
      c.id,
      expanded && c.columns?.length
        ? 80 + Math.min(7, c.columns.length) * 20
        : 74,
    ]),
  );
  const geometry = JSON.stringify(Array.from(heights));
  const topology = JSON.stringify([
    cards.map((c) => c.id),
    links.map((e) => [e.source, e.target]),
  ]);
  const layout = useMemo(() => {
    const [ids, pairs] = JSON.parse(topology) as [string[], [string, string][]];
    const graph = new dagre.graphlib.Graph()
      .setGraph({
        rankdir: compact ? "TB" : "LR",
        ranksep: compact ? 44 : 110,
        nodesep: 40,
      })
      .setDefaultEdgeLabel(() => ({}));
    const heightByNode = new Map<string, number>(JSON.parse(geometry));
    ids.forEach((id) =>
      graph.setNode(id, { width: 220, height: heightByNode.get(id) ?? 74 }),
    );
    pairs.forEach(([from, to]) => {
      if (graph.hasNode(from) && graph.hasNode(to)) graph.setEdge(from, to);
    });
    dagre.layout(graph);
    return new Map(
      ids.map((id) => [
        id,
        {
          x: graph.node(id).x - 110,
          y: graph.node(id).y - (heightByNode.get(id) ?? 74) / 2,
        },
      ]),
    );
  }, [topology, layoutVersion, compact, geometry]);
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
        style: { height: heights.get(c.id) },
        data: {
          label: (
            <>
              <small>{c.kind}</small>
              <b>{c.title}</b>
              <span>{c.detail}</span>
              {expanded &&
                c.columns?.slice(0, 7).map((n, i) => (
                  <small className="designer-graph-column" key={i} title={n}>
                    {n}
                  </small>
                ))}
            </>
          ),
        },
        className:
          "designer-node " +
          (c.kind === "Fact" ? "fact" : "") +
          (c.id === selected ? " focused" : ""),
        targetPosition: compact ? Position.Top : Position.Left,
        sourcePosition: compact ? Position.Bottom : Position.Right,
      })),
    );
  }, [layout, cards, selected, setNodes, offsets]);
  // Refit only when the guided inspector changes the available width.
  useEffect(() => {
    if (!client || inspectorOpen === undefined) return;
    const frame = requestAnimationFrame(() => {
      void client.fitView({ padding: 0.13, maxZoom: 1.15 });
    });
    return () => cancelAnimationFrame(frame);
  }, [client, inspectorOpen]);
  const edges: Edge[] = links.map((e) => ({
    ...e,
    style: {
      strokeDasharray: e.status === "Proposed" ? "5 4" : undefined,
      opacity: e.status === "Rejected" ? 0.45 : 1,
    },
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
        {cards.some((c) => c.columns?.length) && (
          <button
            aria-pressed={expanded}
            onClick={() => {
              expand(!expanded);
            }}
          >
            {t(expanded ? "Collapse columns" : "Expand columns")}
          </button>
        )}
        <input
          aria-label={t("Find a diagram node")}
          type="search"
          placeholder={t("Find a node")}
          value={search}
          onChange={(e) => setSearch(e.target.value)}
        />
        {search && (
          <select
            aria-label={t("Matching nodes")}
            value=""
            onChange={(e) => focus(e.target.value)}
          >
            <option value="">{t("Choose a match")}</option>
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
            persist();
            onReset?.();
            layoutAgain((x) => x + 1);
            requestAnimationFrame(
              () => void client?.fitView({ duration: 150 }),
            );
          }}
        >
          {t("Auto layout")}{" "}
        </button>
        <button
          onClick={() => {
            if (document.fullscreenElement) void document.exitFullscreen();
            else void ref.current?.requestFullscreen();
          }}
        >
          {t("Full screen")}{" "}
        </button>
      </div>
      <div
        className="designer-flow"
        onDragOver={(e) => {
          if (
            onDropStep &&
            e.dataTransfer.types.includes("application/x-daxora-step")
          ) {
            e.preventDefault();
            e.dataTransfer.dropEffect = "copy";
          }
        }}
        onDrop={(e) => {
          const raw = e.dataTransfer.getData("application/x-daxora-step");
          if (onDropStep && raw !== "" && Number.isInteger(Number(raw))) {
            e.preventDefault();
            const ele =
              e.target instanceof Element
                ? e.target.closest(".react-flow__node")
                : null;
            onDropStep(Number(raw), ele?.getAttribute("data-id") ?? undefined);
          }
        }}
      >
        {/* Mount with both endpoints present. An empty pipeline still needs its drop surface. */}
        {(nodes.length > 0 || !cards.length) && (
          <ReactFlow
            nodes={nodes}
            edges={edges}
            onInit={setClient}
            fitView
            fitViewOptions={{ maxZoom: 1.15, padding: 0.13 }}
            onNodesChange={onNodesChange}
            onNodeClick={(_, n) => onSelect(n.id)}
            onEdgeClick={(_, e) => onEdge?.(e.id)}
            onConnect={onConnect}
            nodesConnectable={!!onConnect}
            onNodeDragStop={(_, n) => {
              const previous = positions.current.get(n.id) ?? original(n.id);
              positions.current.set(n.id, n.position);
              persist();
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
        )}
      </div>
    </div>
  );
}
