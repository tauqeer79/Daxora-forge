import { PublicIcon } from "./Icons";
import type { CSSProperties } from "react";
import type { Site } from "./Site";
export function HomeContent({ site }: { site: Site }) {
  return (
    <main>
      {" "}
      <section className={"lx-hero"}>
        <div className={"lx-grid"} aria-hidden={"true"}></div>{" "}
        <div className={"lx-orb a"} aria-hidden={"true"}></div>
        <div className={"lx-orb b"} aria-hidden={"true"}></div>{" "}
        <div className={"lx-hero-in lx-center"}>
          <div className={"lx-copy"}>
            <span className={"lx-badge"}>
              <i></i>
              {site.version && ` Version ${site.version} · `}AI-assisted, people in control
            </span>{" "}
            <h1>
              {"Turn raw data into "}
              <span
                className={"lx-rotate"}
                aria-label={
                  "trusted warehouses, live aggregates, ML predictions and grounded answers"
                }
              >
                <span>{"trusted warehouses"}</span>
                <span>{"live daily totals"}</span>
                <span>{"ML predictions"}</span>
                <span>{"grounded answers"}</span>
              </span>
            </h1>{" "}
            <p>
              {
                "Connect any source, describe what you need in plain words, and Daxora ETL drafts the pipeline. Every step is checked, versioned and governed, so the numbers on your dashboards are numbers you can defend."
              }
            </p>{" "}
            <div className={"lx-actions"}>
              <a
                className="btn lx-primary"
                href={site.authenticated ? "/projects" : "/login"}
              >
                {site.authenticated ? "Open workspace →" : "Sign in →"}
              </a>{" "}
              <a className={"btn lx-ghost"} href={"#inside"}>
                {"See what's inside"}
              </a>
            </div>{" "}
            <ul className={"lx-chips"}>
              <li>
                <PublicIcon
                  kind={2}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" Secrets encrypted on your servers"}
              </li>{" "}
              <li>
                <PublicIcon
                  kind={3}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" AI never runs SQL"}
              </li>{" "}
              <li>
                <PublicIcon
                  kind={4}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" On-premises or your cloud"}
              </li>
            </ul>
          </div>
        </div>{" "}
        <div className={"lx-flow"}>
          <div className={"fd-wrap"}>
            <svg
              className={"fd"}
              viewBox={"0 0 1240 470"}
              role={"img"}
              aria-labelledby={"fd-title fd-desc"}
            >
              <title id={"fd-title"}>
                {"How data flows through Daxora ETL"}
              </title>{" "}
              <desc id={"fd-desc"}>
                {
                  "Sources such as databases, files, APIs and change capture feed pipelines that runtime agents run next to the data. Pipelines load a warehouse modelled as a star, snowflake or one wide table, with rolling aggregates. Machine learning trains models, scores predictions and monitors them. Results reach destinations: warehouses, dashboards, Ask your data and exports. AI assists every stage."
                }
              </desc>{" "}
              <defs>
                <linearGradient id={"fd-ai"} x1={"0"} x2={"1"}>
                  <stop offset={"0"} stopColor={"#29cdf1"}></stop>
                  <stop offset={".5"} stopColor={"#a78bfa"}></stop>
                  <stop offset={"1"} stopColor={"#7ef0b0"}></stop>
                </linearGradient>
              </defs>{" "}
              <g className={"fd-links"}>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "0ms" } as CSSProperties}
                  d={"M220 94 C235 94 225 193 245 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "120ms" } as CSSProperties}
                  d={"M220 160 C235 160 225 193 245 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "240ms" } as CSSProperties}
                  d={"M220 226 C235 226 225 193 245 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "360ms" } as CSSProperties}
                  d={"M220 292 C235 292 225 193 245 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "200ms" } as CSSProperties}
                  d={"M245 193 C265 193 255 94 270 94"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "320ms" } as CSSProperties}
                  d={"M245 193 C265 193 255 160 270 160"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "440ms" } as CSSProperties}
                  d={"M245 193 C265 193 255 226 270 226"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "560ms" } as CSSProperties}
                  d={"M245 193 C265 193 255 292 270 292"}
                ></path>
                <circle
                  className={"fd-bus"}
                  style={{ "--d": "0ms" } as CSSProperties}
                  cx={"245"}
                  cy={"193"}
                  r={"5"}
                ></circle>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "400ms" } as CSSProperties}
                  d={"M470 94 C485 94 475 193 495 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "520ms" } as CSSProperties}
                  d={"M470 160 C485 160 475 193 495 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "640ms" } as CSSProperties}
                  d={"M470 226 C485 226 475 193 495 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "760ms" } as CSSProperties}
                  d={"M470 292 C485 292 475 193 495 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "600ms" } as CSSProperties}
                  d={"M495 193 C515 193 505 94 520 94"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "720ms" } as CSSProperties}
                  d={"M495 193 C515 193 505 160 520 160"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "840ms" } as CSSProperties}
                  d={"M495 193 C515 193 505 226 520 226"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "960ms" } as CSSProperties}
                  d={"M495 193 C515 193 505 292 520 292"}
                ></path>
                <circle
                  className={"fd-bus"}
                  style={{ "--d": "400ms" } as CSSProperties}
                  cx={"495"}
                  cy={"193"}
                  r={"5"}
                ></circle>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "800ms" } as CSSProperties}
                  d={"M720 94 C735 94 725 193 745 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "920ms" } as CSSProperties}
                  d={"M720 160 C735 160 725 193 745 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1040ms" } as CSSProperties}
                  d={"M720 226 C735 226 725 193 745 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1160ms" } as CSSProperties}
                  d={"M720 292 C735 292 725 193 745 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1000ms" } as CSSProperties}
                  d={"M745 193 C765 193 755 94 770 94"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1120ms" } as CSSProperties}
                  d={"M745 193 C765 193 755 160 770 160"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1240ms" } as CSSProperties}
                  d={"M745 193 C765 193 755 226 770 226"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1360ms" } as CSSProperties}
                  d={"M745 193 C765 193 755 292 770 292"}
                ></path>
                <circle
                  className={"fd-bus"}
                  style={{ "--d": "800ms" } as CSSProperties}
                  cx={"745"}
                  cy={"193"}
                  r={"5"}
                ></circle>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1200ms" } as CSSProperties}
                  d={"M970 94 C985 94 975 193 995 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1320ms" } as CSSProperties}
                  d={"M970 160 C985 160 975 193 995 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1440ms" } as CSSProperties}
                  d={"M970 226 C985 226 975 193 995 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1560ms" } as CSSProperties}
                  d={"M970 292 C985 292 975 193 995 193"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1400ms" } as CSSProperties}
                  d={"M995 193 C1015 193 1005 94 1020 94"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1520ms" } as CSSProperties}
                  d={"M995 193 C1015 193 1005 160 1020 160"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1640ms" } as CSSProperties}
                  d={"M995 193 C1015 193 1005 226 1020 226"}
                ></path>
                <path
                  className={"fd-flow"}
                  style={{ "--d": "1760ms" } as CSSProperties}
                  d={"M995 193 C1015 193 1005 292 1020 292"}
                ></path>
                <circle
                  className={"fd-bus"}
                  style={{ "--d": "1200ms" } as CSSProperties}
                  cx={"995"}
                  cy={"193"}
                  r={"5"}
                ></circle>
              </g>
              <g
                className={"fd-col"}
                style={{ "--c": "#29cdf1" } as CSSProperties}
              >
                <text
                  className={"fd-head"}
                  x={"120"}
                  y={"44"}
                  text-anchor={"middle"}
                >
                  {"SOURCES"}
                </text>
                <g
                  className={"fd-node"}
                  style={{ "--d": "0ms" } as CSSProperties}
                >
                  <rect
                    x={"20"}
                    y={"66"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(32 81)"}>
                    <svg
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    >
                      <ellipse cx={"12"} cy={"5"} rx={"8"} ry={"3"}></ellipse>
                      <path d={"M4 5v14c0 1.7 3.6 3 8 3s8-1.3 8-3V5"}></path>
                      <path d={"M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3"}></path>
                    </svg>
                  </g>{" "}
                  <text className={"fd-name"} x={"64"} y={"90"}>
                    {"Databases"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"64"} y={"107"}>
                    {"SQL Server and Oracle"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "150ms" } as CSSProperties}
                >
                  <rect
                    x={"20"}
                    y={"132"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(32 147)"}>
                    <PublicIcon
                      kind={5}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"64"} y={"156"}>
                    {"Files"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"64"} y={"173"}>
                    {"Excel, CSV, Parquet"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "300ms" } as CSSProperties}
                >
                  <rect
                    x={"20"}
                    y={"198"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(32 213)"}>
                    <PublicIcon
                      kind={6}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"64"} y={"222"}>
                    {"APIs and apps"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"64"} y={"239"}>
                    {"REST, OData, Odoo, SAP"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "450ms" } as CSSProperties}
                >
                  <rect
                    x={"20"}
                    y={"264"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(32 279)"}>
                    <PublicIcon
                      kind={7}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"64"} y={"288"}>
                    {"Change capture"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"64"} y={"305"}>
                    {"Only changed rows"}
                  </text>
                </g>
                <path className={"fd-up"} d={"M120 350 V326"}></path>
              </g>
              <g
                className={"fd-col"}
                style={{ "--c": "#8fb4ff" } as CSSProperties}
              >
                <text
                  className={"fd-head"}
                  x={"370"}
                  y={"44"}
                  text-anchor={"middle"}
                >
                  {"PIPELINES"}
                </text>
                <g
                  className={"fd-node"}
                  style={{ "--d": "700ms" } as CSSProperties}
                >
                  <rect
                    x={"270"}
                    y={"66"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(282 81)"}>
                    <PublicIcon
                      kind={8}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"314"} y={"90"}>
                    {"Load"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"314"} y={"107"}>
                    {"Full or incremental"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "850ms" } as CSSProperties}
                >
                  <rect
                    x={"270"}
                    y={"132"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(282 147)"}>
                    <PublicIcon
                      kind={9}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"314"} y={"156"}>
                    {"Transform"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"314"} y={"173"}>
                    {"No-code, SQL, Python"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1000ms" } as CSSProperties}
                >
                  <rect
                    x={"270"}
                    y={"198"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(282 213)"}>
                    <PublicIcon
                      kind={3}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"314"} y={"222"}>
                    {"Quality"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"314"} y={"239"}>
                    {"Rules and quarantine"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1150ms" } as CSSProperties}
                >
                  <rect
                    x={"270"}
                    y={"264"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(282 279)"}>
                    <PublicIcon
                      kind={10}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"314"} y={"288"}>
                    {"Runtime agents"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"314"} y={"305"}>
                    {"Run next to your data"}
                  </text>
                </g>
                <path className={"fd-up"} d={"M370 350 V326"}></path>
              </g>
              <g
                className={"fd-col"}
                style={{ "--c": "#7ef0b0" } as CSSProperties}
              >
                <text
                  className={"fd-head"}
                  x={"620"}
                  y={"44"}
                  text-anchor={"middle"}
                >
                  {"WAREHOUSE"}
                </text>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1400ms" } as CSSProperties}
                >
                  <rect
                    x={"520"}
                    y={"66"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(532 81)"}>
                    <PublicIcon
                      kind={11}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"564"} y={"90"}>
                    {"Star schema"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"564"} y={"107"}>
                    {"Facts and dimensions"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1550ms" } as CSSProperties}
                >
                  <rect
                    x={"520"}
                    y={"132"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(532 147)"}>
                    <PublicIcon
                      kind={12}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"564"} y={"156"}>
                    {"Snowflake"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"564"} y={"173"}>
                    {"Shared parent tables"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1700ms" } as CSSProperties}
                >
                  <rect
                    x={"520"}
                    y={"198"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(532 213)"}>
                    <PublicIcon
                      kind={13}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"564"} y={"222"}>
                    {"One wide table"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"564"} y={"239"}>
                    {"No joins, ML-ready"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "1850ms" } as CSSProperties}
                >
                  <rect
                    x={"520"}
                    y={"264"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(532 279)"}>
                    <PublicIcon
                      kind={14}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"564"} y={"288"}>
                    {"Rolling aggregates"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"564"} y={"305"}>
                    {"Day, week, month, live"}
                  </text>
                </g>
                <path className={"fd-up"} d={"M620 350 V326"}></path>
              </g>
              <g
                className={"fd-col"}
                style={{ "--c": "#c4a7ff" } as CSSProperties}
              >
                <text
                  className={"fd-head"}
                  x={"870"}
                  y={"44"}
                  text-anchor={"middle"}
                >
                  {"ML AND PREDICTIONS"}
                </text>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2100ms" } as CSSProperties}
                >
                  <rect
                    x={"770"}
                    y={"66"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(782 81)"}>
                    <PublicIcon
                      kind={15}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"814"} y={"90"}>
                    {"Train"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"814"} y={"107"}>
                    {"AutoML compares models"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2250ms" } as CSSProperties}
                >
                  <rect
                    x={"770"}
                    y={"132"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(782 147)"}>
                    <PublicIcon
                      kind={16}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"814"} y={"156"}>
                    {"Predict"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"814"} y={"173"}>
                    {"Scores inside pipelines"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2400ms" } as CSSProperties}
                >
                  <rect
                    x={"770"}
                    y={"198"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(782 213)"}>
                    <PublicIcon
                      kind={17}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"814"} y={"222"}>
                    {"Monitor"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"814"} y={"239"}>
                    {"Input and score drift"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2550ms" } as CSSProperties}
                >
                  <rect
                    x={"770"}
                    y={"264"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(782 279)"}>
                    <PublicIcon
                      kind={18}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"814"} y={"288"}>
                    {"Forecast"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"814"} y={"305"}>
                    {"Trends and anomalies"}
                  </text>
                </g>
                <path className={"fd-up"} d={"M870 350 V326"}></path>
              </g>
              <g
                className={"fd-col"}
                style={{ "--c": "#ffd36e" } as CSSProperties}
              >
                <text
                  className={"fd-head"}
                  x={"1120"}
                  y={"44"}
                  text-anchor={"middle"}
                >
                  {"DESTINATIONS"}
                </text>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2800ms" } as CSSProperties}
                >
                  <rect
                    x={"1020"}
                    y={"66"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(1032 81)"}>
                    <PublicIcon
                      kind={19}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"1064"} y={"90"}>
                    {"Warehouses"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"1064"} y={"107"}>
                    {"Fabric and Snowflake"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "2950ms" } as CSSProperties}
                >
                  <rect
                    x={"1020"}
                    y={"132"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(1032 147)"}>
                    <PublicIcon
                      kind={20}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"1064"} y={"156"}>
                    {"Dashboards"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"1064"} y={"173"}>
                    {"Charts and e-mail"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "3100ms" } as CSSProperties}
                >
                  <rect
                    x={"1020"}
                    y={"198"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(1032 213)"}>
                    <PublicIcon
                      kind={21}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"1064"} y={"222"}>
                    {"Ask your data"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"1064"} y={"239"}>
                    {"Approved queries only"}
                  </text>
                </g>
                <g
                  className={"fd-node"}
                  style={{ "--d": "3250ms" } as CSSProperties}
                >
                  <rect
                    x={"1020"}
                    y={"264"}
                    width={"200"}
                    height={"56"}
                    rx={"12"}
                  ></rect>{" "}
                  <g transform={"translate(1032 279)"}>
                    <PublicIcon
                      kind={22}
                      className={"ico"}
                      width={"22"}
                      height={"22"}
                      viewBox={"0 0 24 24"}
                      fill={"none"}
                      stroke={"currentColor"}
                      strokeWidth={"1.8"}
                      strokeLinecap={"round"}
                      strokeLinejoin={"round"}
                      aria-hidden={"true"}
                    />
                  </g>{" "}
                  <text className={"fd-name"} x={"1064"} y={"288"}>
                    {"Exports and APIs"}
                  </text>{" "}
                  <text className={"fd-sub"} x={"1064"} y={"305"}>
                    {"Files and reverse ETL"}
                  </text>
                </g>
                <path className={"fd-up"} d={"M1120 350 V326"}></path>
              </g>
              <g className={"fd-aiband"}>
                <rect
                  x={"20"}
                  y={"356"}
                  width={"1200"}
                  height={"96"}
                  rx={"18"}
                ></rect>{" "}
                <g transform={"translate(36 368)"}>
                  <PublicIcon
                    kind={23}
                    className={"ico"}
                    width={"20"}
                    height={"20"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                </g>{" "}
                <text className={"fd-ai-title"} x={"62"} y={"384"}>
                  {"AI assists every stage · you review and approve"}
                </text>
                <g
                  className={"fd-chip"}
                  style={{ "--d": "300ms" } as CSSProperties}
                >
                  <rect
                    x={"20"}
                    y={"400"}
                    width={"200"}
                    height={"36"}
                    rx={"18"}
                  ></rect>{" "}
                  <text x={"120"} y={"423"} text-anchor={"middle"}>
                    {"Detects keys and types"}
                  </text>
                </g>
                <g
                  className={"fd-chip"}
                  style={{ "--d": "1000ms" } as CSSProperties}
                >
                  <rect
                    x={"270"}
                    y={"400"}
                    width={"200"}
                    height={"36"}
                    rx={"18"}
                  ></rect>{" "}
                  <text x={"370"} y={"423"} text-anchor={"middle"}>
                    {"Drafts steps from words"}
                  </text>
                </g>
                <g
                  className={"fd-chip"}
                  style={{ "--d": "1700ms" } as CSSProperties}
                >
                  <rect
                    x={"520"}
                    y={"400"}
                    width={"200"}
                    height={"36"}
                    rx={"18"}
                  ></rect>{" "}
                  <text x={"620"} y={"423"} text-anchor={"middle"}>
                    {"Recommends the model"}
                  </text>
                </g>
                <g
                  className={"fd-chip"}
                  style={{ "--d": "2400ms" } as CSSProperties}
                >
                  <rect
                    x={"770"}
                    y={"400"}
                    width={"200"}
                    height={"36"}
                    rx={"18"}
                  ></rect>{" "}
                  <text x={"870"} y={"423"} text-anchor={"middle"}>
                    {"AutoML and explanations"}
                  </text>
                </g>
                <g
                  className={"fd-chip"}
                  style={{ "--d": "3100ms" } as CSSProperties}
                >
                  <rect
                    x={"1020"}
                    y={"400"}
                    width={"200"}
                    height={"36"}
                    rx={"18"}
                  ></rect>{" "}
                  <text x={"1120"} y={"423"} text-anchor={"middle"}>
                    {"Answers in plain English"}
                  </text>
                </g>
              </g>
            </svg>
          </div>
        </div>
      </section>{" "}
      <section
        className={"lx-marquee"}
        id={"integrations"}
        aria-label={"Supported sources and destinations"}
      >
        <div className={"lx-track"}>
          <span aria-hidden={"false"}>{"SQL Server"}</span>
          <span aria-hidden={"false"}>{"Oracle"}</span>
          <span aria-hidden={"false"}>{"PostgreSQL"}</span>
          <span aria-hidden={"false"}>{"MySQL"}</span>
          <span aria-hidden={"false"}>{"ODBC"}</span>
          <span aria-hidden={"false"}>{"Dremio"}</span>
          <span aria-hidden={"false"}>{"Excel"}</span>
          <span aria-hidden={"false"}>{"CSV"}</span>
          <span aria-hidden={"false"}>{"JSON"}</span>
          <span aria-hidden={"false"}>{"Parquet"}</span>
          <span aria-hidden={"false"}>{"REST APIs"}</span>
          <span aria-hidden={"false"}>{"OData"}</span>
          <span aria-hidden={"false"}>{"Git"}</span>
          <span aria-hidden={"false"}>{"OpenAI-compatible LLMs"}</span>
          <span aria-hidden={"false"}>{"Azure OpenAI"}</span>
          <span aria-hidden={"false"}>{"Anthropic"}</span>
          <span aria-hidden={"true"}>{"SQL Server"}</span>
          <span aria-hidden={"true"}>{"Oracle"}</span>
          <span aria-hidden={"true"}>{"PostgreSQL"}</span>
          <span aria-hidden={"true"}>{"MySQL"}</span>
          <span aria-hidden={"true"}>{"ODBC"}</span>
          <span aria-hidden={"true"}>{"Dremio"}</span>
          <span aria-hidden={"true"}>{"Excel"}</span>
          <span aria-hidden={"true"}>{"CSV"}</span>
          <span aria-hidden={"true"}>{"JSON"}</span>
          <span aria-hidden={"true"}>{"Parquet"}</span>
          <span aria-hidden={"true"}>{"REST APIs"}</span>
          <span aria-hidden={"true"}>{"OData"}</span>
          <span aria-hidden={"true"}>{"Git"}</span>
          <span aria-hidden={"true"}>{"OpenAI-compatible LLMs"}</span>
          <span aria-hidden={"true"}>{"Azure OpenAI"}</span>
          <span aria-hidden={"true"}>{"Anthropic"}</span>
        </div>
      </section>{" "}
      <section className={"lx-section"} id={"trust"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"Trust"}</span>{" "}
          <h2>
            {"Keep every load trustworthy, from messy source to dashboard"}
          </h2>{" "}
          <p>
            {
              "Checks, clean-up and fixes run inside the pipeline, so problems are caught and explained before anyone sees a number."
            }
          </p>
        </div>{" "}
        <div className={"lx-proof"}>
          <div className={"lx-proof-row reveal"}>
            <div className={"lx-proof-copy"}>
              <h3>{"Bad rows stop before the warehouse"}</h3>{" "}
              <p>
                {
                  "Quality rules check every row. Rows that fail are quarantined with the reason, and the load commits only when the rules pass."
                }
              </p>
            </div>{" "}
            <div
              className={"lx-card"}
              aria-label={
                "Example: a load that wrote valid rows and quarantined three"
              }
            >
              <div className={"lx-card-top"}>
                <PublicIcon
                  kind={3}
                  className={"ico"}
                  width={"16"}
                  height={"16"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />{" "}
                <b>{"Only load rows with a valid emirate"}</b>
              </div>{" "}
              <div className={"lx-stats"}>
                <div>
                  <b>{"4,812"}</b>
                  <span>{"rows written"}</span>
                </div>{" "}
                <div>
                  <b className={"warn"}>{"3"}</b>
                  <span>{"rows quarantined"}</span>
                </div>
              </div>{" "}
              <span className={"lx-pill ok"}>
                <PublicIcon
                  kind={24}
                  className={"ico"}
                  width={"13"}
                  height={"13"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" Rules verified"}
              </span>
            </div>
          </div>{" "}
          <div className={"lx-proof-row flip reveal"}>
            <div className={"lx-proof-copy"}>
              <h3>{"Messy labels become clean columns"}</h3>{" "}
              <p>
                {
                  "Describe the result you want. AI drafts the steps and a mapping for packed labels; you review it once, and every nightly load uses it with no AI involved."
                }
              </p>
            </div>{" "}
            <div
              className={"lx-card"}
              aria-label={
                "Example: a packed label split into measure, category and weight"
              }
            >
              <div className={"lx-card-top"}>
                <PublicIcon
                  kind={23}
                  className={"ico"}
                  width={"16"}
                  height={"16"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />{" "}
                <b>{"Describe the result"}</b>{" "}
                <span className={"lx-pill soft"}>{"Mapping reviewed"}</span>
              </div>{" "}
              <div className={"lx-diff"}>
                <small>{"Before"}</small>{" "}
                <code>{"Price index (100=2019) | Villas (weight 0.2601)"}</code>{" "}
                <small>{"After"}</small>{" "}
                <div className={"lx-kv"}>
                  <span>
                    {"Measure "}
                    <b>{"Price index"}</b>
                  </span>
                  <span>
                    {"Category "}
                    <b>{"Villas"}</b>
                  </span>
                  <span>
                    {"Weight "}
                    <b>{"0.2601"}</b>
                  </span>
                </div>
              </div>{" "}
              <span className={"lx-pill ok"}>
                <PublicIcon
                  kind={24}
                  className={"ico"}
                  width={"13"}
                  height={"13"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" Same rows · checks passed"}
              </span>
            </div>
          </div>{" "}
          <div className={"lx-proof-row reveal"}>
            <div className={"lx-proof-copy"}>
              <h3>{"Failures come with a fix"}</h3>{" "}
              <p>
                {
                  "When a run fails, Daxora ETL explains why in plain words and offers the fix. Apply it, re-run, and the summary tells everyone it is green again."
                }
              </p>
            </div>{" "}
            <div
              className={"lx-card"}
              aria-label={"Example: a failed load with a one-click fix"}
            >
              <div className={"lx-card-top"}>
                <PublicIcon
                  kind={25}
                  className={"ico"}
                  width={"16"}
                  height={"16"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />{" "}
                <b>{"Nightly sales load failed"}</b>
              </div>{" "}
              <p className={"lx-why"}>
                {"Column "}
                <code>{"Cust_Name"}</code>
                {" was renamed to "}
                <code>{"Customer_Name"}</code>
                {" in the source."}
              </p>{" "}
              <div className={"lx-fix"}>
                <span>{"Map Customer_Name to Cust_Name and re-run"}</span>
                <span className={"lx-pill ok"}>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Re-run passed"}
                </span>
              </div>
            </div>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section lx-alt"} id={"ai"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"AI, with people in control"}</span>{" "}
          <h2>{"Describe what you need. Review the draft. Run it."}</h2>{" "}
          <p>
            {
              "Every AI answer is a draft made of ordinary steps and approved queries, checked against your real columns before you see it."
            }
          </p>
        </div>{" "}
        <div className={"lx-demo reveal"}>
          <input
            type={"radio"}
            name={"lx-demo"}
            id={"lx-demo-0"}
            defaultChecked
          />
          <input type={"radio"} name={"lx-demo"} id={"lx-demo-1"} />
          <input type={"radio"} name={"lx-demo"} id={"lx-demo-2"} />
          <input type={"radio"} name={"lx-demo"} id={"lx-demo-3"} />
          <div className={"lx-tablist"}>
            <label htmlFor={"lx-demo-0"}>
              <PublicIcon
                kind={26}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Build a pipeline"}
            </label>
            <label htmlFor={"lx-demo-1"}>
              <PublicIcon
                kind={23}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Describe the result"}
            </label>
            <label htmlFor={"lx-demo-2"}>
              <PublicIcon
                kind={21}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Ask your data"}
            </label>
            <label htmlFor={"lx-demo-3"}>
              <PublicIcon
                kind={27}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Predict"}
            </label>
          </div>
          <div className={"lx-demo-panel"}>
            <div className={"lx-demo-copy"}>
              <h3>{"A pipeline from a goal"}</h3>
              <p>
                {
                  "Say what the table should contain. Daxora ETL drafts the steps, rules and target, and the designer previews the real output."
                }
              </p>
            </div>{" "}
            <div className={"lx-card lx-chat"}>
              <div className={"lx-ask"}>
                <PublicIcon
                  kind={28}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {
                  " Load yesterday's orders, keep paid ones, add VAT and total per branch."
                }
              </div>{" "}
              <ol>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Filter: status is Paid"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Derive: VAT = 5% of amount"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Aggregate: total per branch and day"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Rule: amount is never negative"}
                </li>
              </ol>{" "}
              <span className={"lx-pill soft"}>
                {"Draft · 4 steps, all checked"}
              </span>
            </div>
          </div>
          <div className={"lx-demo-panel"}>
            <div className={"lx-demo-copy"}>
              <h3>{"The result you want, from messy files"}</h3>
              <p>
                {
                  "Upload a sample of the wanted output or describe it. Labels are mapped once, reviewed by you, and reused every night."
                }
              </p>
            </div>{" "}
            <div className={"lx-card lx-chat"}>
              <div className={"lx-ask"}>
                <PublicIcon
                  kind={28}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {
                  " Join the catalogue, split BREAKDOWN into measure, categories and weight, flag partial quarters."
                }
              </div>{" "}
              <ol>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Lookup: catalogue on CODE"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Mapping: 159 labels, 3 to review"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Derive: period type, year, quarter"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Rule: warn on a new label"}
                </li>
              </ol>{" "}
              <span className={"lx-pill soft"}>
                {"Draft · ready for review"}
              </span>
            </div>
          </div>
          <div className={"lx-demo-panel"}>
            <div className={"lx-demo-copy"}>
              <h3>{"Plain-English questions, approved answers"}</h3>
              <p>
                {
                  "People ask in their own words; answers come only from queries your team approved, with a chart."
                }
              </p>
            </div>{" "}
            <div className={"lx-card lx-chat"}>
              <div className={"lx-ask"}>
                <PublicIcon
                  kind={28}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" How many golden residences were issued in 2025?"}
              </div>{" "}
              <ol>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Matched approved question: residences by type and year"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Filter: type = Golden, year = 2025"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Chart: one number with the trend"}
                </li>
              </ol>{" "}
              <span className={"lx-pill soft"}>
                {"Answer · from an approved query"}
              </span>
            </div>
          </div>
          <div className={"lx-demo-panel"}>
            <div className={"lx-demo-copy"}>
              <h3>{"Predictions inside the warehouse"}</h3>
              <p>
                {
                  "Train and compare models visually, then score rows inside a pipeline with explanations people can read."
                }
              </p>
            </div>{" "}
            <div className={"lx-card lx-chat"}>
              <div className={"lx-ask"}>
                <PublicIcon
                  kind={28}
                  className={"ico"}
                  width={"14"}
                  height={"14"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
                {" Which customers are likely to churn next month?"}
              </div>{" "}
              <ol>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" AutoML: 3 models compared"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Best: gradient boosting"}
                </li>
                <li>
                  <PublicIcon
                    kind={24}
                    className={"ico"}
                    width={"13"}
                    height={"13"}
                    viewBox={"0 0 24 24"}
                    fill={"none"}
                    stroke={"currentColor"}
                    strokeWidth={"1.8"}
                    strokeLinecap={"round"}
                    strokeLinejoin={"round"}
                    aria-hidden={"true"}
                  />
                  {" Score step: probability and top reasons"}
                </li>
              </ol>{" "}
              <span className={"lx-pill soft"}>
                {"Model · ready to promote"}
              </span>
            </div>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section"} id={"uses"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"Use cases"}</span>{" "}
          <h2>{"Turn manual data work into reliable loads"}</h2>{" "}
          <p>
            {
              "Start with the work your team repeats every week, and let Daxora ETL keep it running as sources change."
            }
          </p>
        </div>{" "}
        <div className={"lx-uses"}>
          <article
            className={"lx-use reveal"}
            style={{ "--d": "0ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#0b6fd1" } as CSSProperties}
            >
              <PublicIcon
                kind={6}
                className={"ico"}
                width={"24"}
                height={"24"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Keep systems in sync"}</h3>{" "}
            <p>
              {
                "Load databases, files and business apps on a schedule, with only the changed rows each time."
              }
            </p>{" "}
            <a href={"#inside"}>{"Explore loading →"}</a>
          </article>
          <article
            className={"lx-use reveal"}
            style={{ "--d": "80ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#7c4dff" } as CSSProperties}
            >
              <PublicIcon
                kind={13}
                className={"ico"}
                width={"24"}
                height={"24"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Turn spreadsheets into a warehouse"}</h3>{" "}
            <p>
              {
                "Replace manual Excel clean-up with a reviewed, repeatable pipeline that joins and fixes the sheets for you."
              }
            </p>{" "}
            <a href={"#ai"}>{"Explore Quick load →"}</a>
          </article>
          <article
            className={"lx-use reveal"}
            style={{ "--d": "160ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#1f9d55" } as CSSProperties}
            >
              <PublicIcon
                kind={20}
                className={"ico"}
                width={"24"}
                height={"24"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Give dashboards numbers you can defend"}</h3>{" "}
            <p>
              {
                "Quality rules, freshness targets and lineage behind every chart, so a number can be traced to its source."
              }
            </p>{" "}
            <a href={"#trust"}>{"Explore safeguards →"}</a>
          </article>
        </div>
      </section>{" "}
      <section className={"lx-section"} id={"inside"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"One platform"}</span>{" "}
          <h2>{"Everything from the first connection to the last answer"}</h2>{" "}
          <p>
            {
              "Data engineering, analytics engineering, machine learning and generative AI in one governed workspace."
            }
          </p>
        </div>{" "}
        <div className={"lx-pillars"}>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "0ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#0b6fd1" } as CSSProperties}
            >
              <PublicIcon
                kind={6}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Connect and load"}</h3>{" "}
            <p>
              {
                "Databases, files and APIs through one form, with keys, types and change columns detected for you."
              }
            </p>{" "}
            <ul>
              <li>{"Full, incremental and change-tracking loads"}</li>
              <li>{"Append, replace, upsert and history (SCD 2)"}</li>
              <li>
                {"Quick load: tables to a scheduled warehouse in one click"}
              </li>
            </ul>
          </article>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "70ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#7c4dff" } as CSSProperties}
            >
              <PublicIcon
                kind={23}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Build without code"}</h3>{" "}
            <p>
              {
                "Describe a pipeline, or any single step, in plain words. AI drafts it; you review the evidence and approve."
              }
            </p>{" "}
            <ul>
              <li>{"Visual designer with live previews"}</li>
              <li>{'"Describe this step" on every no-code step'}</li>
              <li>{"SQL and Python steps when you need them"}</li>
            </ul>
          </article>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "140ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#1f9d55" } as CSSProperties}
            >
              <PublicIcon
                kind={3}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Quality you can prove"}</h3>{" "}
            <p>
              {
                "Rules, quarantine, drift alerts and reconciliation run before anything commits."
              }
            </p>{" "}
            <ul>
              <li>{"All-or-nothing loads"}</li>
              <li>{"Freshness targets and one-click fixes"}</li>
              <li>{"Column-level lineage and impact"}</li>
            </ul>
          </article>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "210ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#e8710a" } as CSSProperties}
            >
              <PublicIcon
                kind={14}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Live aggregates"}</h3>{" "}
            <p>
              {
                "Daily, weekly and monthly summaries that keep today current and freeze closed periods."
              }
            </p>{" "}
            <ul>
              <li>{"Open period refreshed every few minutes"}</li>
              <li>{"Week start of your choice"}</li>
              <li>{"Built for very large fact tables"}</li>
            </ul>
          </article>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "280ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#d6336c" } as CSSProperties}
            >
              <PublicIcon
                kind={27}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Visual machine learning"}</h3>{" "}
            <p>
              {
                "AutoML, explanations and drift monitoring, with models scored inside pipelines."
              }
            </p>{" "}
            <ul>
              <li>{"Linear, random forest and gradient boosting"}</li>
              <li>{"Feature importance and per-row explanations"}</li>
              <li>{"Score drift (PSI) and model health"}</li>
            </ul>
          </article>
          <article
            className={"lx-pillar reveal"}
            style={{ "--d": "350ms" } as CSSProperties}
          >
            <div
              className={"lx-pi"}
              style={{ "--c": "#0aa2c0" } as CSSProperties}
            >
              <PublicIcon
                kind={29}
                className={"ico"}
                width={"26"}
                height={"26"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
            </div>{" "}
            <h3>{"Generative AI, grounded"}</h3>{" "}
            <p>
              {
                "Prompt studio, knowledge banks with cited answers, PII redaction and token budgets."
              }
            </p>{" "}
            <ul>
              <li>{"OpenAI-compatible, Azure and Anthropic"}</li>
              <li>{"Answers only from your documents"}</li>
              <li>{"Usage and cost per team"}</li>
            </ul>
          </article>
        </div>
      </section>{" "}
      <section className={"lx-section lx-split"}>
        <div className={"lx-copy2 reveal"}>
          <span className={"lx-kicker"}>{"Rolling aggregates"}</span>{" "}
          <h2>{"Today stays live. Yesterday becomes final."}</h2>{" "}
          <p>
            {
              "Large tables are summarised by day, week and month in your warehouse. The open period is recomputed every few minutes; closed periods are written once and never touched again; the next day starts fresh, automatically."
            }
          </p>{" "}
          <ul className={"lx-ticks"}>
            <li>
              {
                "Daily, weekly (Monday, Sunday or Saturday start) and monthly grains"
              }
            </li>{" "}
            <li>
              {
                "Only the open period is rebuilt, so refreshes stay fast on huge tables"
              }
            </li>{" "}
            <li>
              {
                "Late data inside a look-back window is picked up before a period closes"
              }
            </li>
          </ul>
        </div>{" "}
        <div
          className={"lx-bars reveal"}
          aria-label={"Seven closed days and a live day that keeps growing"}
        >
          <div className={"lx-bars-top"}>
            <b>{"Sales by day"}</b>
            <span className={"lx-live"}>
              <i></i>
              {" Today · refreshing every 15 min"}
            </span>
          </div>{" "}
          <div className={"lx-bars-chart"}>
            <div
              className={"lx-bar"}
              style={{ "--h": "52%", "--d": "0ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Mon"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "64%", "--d": "90ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Tue"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "58%", "--d": "180ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Wed"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "71%", "--d": "270ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Thu"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "66%", "--d": "360ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Fri"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "80%", "--d": "450ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Sat"}</small>
            </div>
            <div
              className={"lx-bar"}
              style={{ "--h": "74%", "--d": "540ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Sun"}</small>
            </div>
            <div
              className={"lx-bar open"}
              style={{ "--h": "46%", "--d": "630ms" } as CSSProperties}
            >
              <span></span>
              <small>{"Today"}</small>
            </div>
          </div>{" "}
          <div className={"lx-legend"}>
            <span>
              <i className={"closed"}></i>
              {" Final"}
            </span>
            <span>
              <i className={"open"}></i>
              {" Open, recomputed"}
            </span>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section lx-dark"} id={"how"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"How it works"}</span>{" "}
          <h2>{"From tables to a trusted warehouse in four steps"}</h2>{" "}
          <p>{"Most of the work is automated; you review and decide."}</p>
        </div>{" "}
        <ol className={"lx-steps"}>
          <li className={"reveal"} style={{ "--d": "0ms" } as CSSProperties}>
            <span className={"lx-num"}>{"1"}</span>
            <h3>{"Pick tables"}</h3>
            <p>
              {
                "Choose a database or files. Keys, types and last-modified columns are detected for you."
              }
            </p>
          </li>
          <li className={"reveal"} style={{ "--d": "120ms" } as CSSProperties}>
            <span className={"lx-num"}>{"2"}</span>
            <h3>{"Get a model"}</h3>
            <p>
              {
                "Relationships are found with evidence; star, snowflake or one wide table is recommended, with the reasons."
              }
            </p>
          </li>
          <li className={"reveal"} style={{ "--d": "240ms" } as CSSProperties}>
            <span className={"lx-num"}>{"3"}</span>
            <h3>{"Build in one click"}</h3>
            <p>
              {
                "Pipelines, quality rules, deployment, run order and schedule are created together."
              }
            </p>
          </li>
          <li className={"reveal"} style={{ "--d": "360ms" } as CSSProperties}>
            <span className={"lx-num"}>{"4"}</span>
            <h3>{"Stay on top"}</h3>
            <p>
              {
                "Freshness, reconciliation and one-click fixes; a daily summary says what needs you."
              }
            </p>
          </li>
        </ol>
      </section>{" "}
      <section className={"lx-section"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"Feature tour"}</span>{" "}
          <h2>{"What's inside"}</h2>{" "}
          <p>{"Pick an area to see its features."}</p>
        </div>{" "}
        <div className={"lx-tabs reveal"}>
          <input
            type={"radio"}
            name={"lx-tab"}
            id={"lx-tab-0"}
            defaultChecked
          />
          <input type={"radio"} name={"lx-tab"} id={"lx-tab-1"} />
          <input type={"radio"} name={"lx-tab"} id={"lx-tab-2"} />
          <input type={"radio"} name={"lx-tab"} id={"lx-tab-3"} />
          <input type={"radio"} name={"lx-tab"} id={"lx-tab-4"} />
          <div className={"lx-tablist"}>
            <label htmlFor={"lx-tab-0"}>
              <PublicIcon
                kind={26}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Build"}
            </label>
            <label htmlFor={"lx-tab-1"}>
              <PublicIcon
                kind={18}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Operate"}
            </label>
            <label htmlFor={"lx-tab-2"}>
              <PublicIcon
                kind={27}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" ML and AI"}
            </label>
            <label htmlFor={"lx-tab-3"}>
              <PublicIcon
                kind={28}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Collaborate"}
            </label>
            <label htmlFor={"lx-tab-4"}>
              <PublicIcon
                kind={3}
                className={"ico"}
                width={"16"}
                height={"16"}
                viewBox={"0 0 24 24"}
                fill={"none"}
                stroke={"currentColor"}
                strokeWidth={"1.8"}
                strokeLinecap={"round"}
                strokeLinejoin={"round"}
                aria-hidden={"true"}
              />
              {" Govern"}
            </label>
          </div>
          <div className={"lx-panel"}>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={8}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Quick load"}</b>
                <p>
                  {
                    "Pick tables; get keys, incremental loads, rules, deployment and schedule in one click."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={11}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Recommended models"}</b>
                <p>
                  {
                    "Facts and dimensions from evidence; star, snowflake or one wide table with reasons."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={9}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Transform steps"}</b>
                <p>
                  {
                    "Filters, calculations, lookups, aggregates, pivots, windows, unions and more."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={30}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"SQL, Python and notebooks"}</b>
                <p>
                  {
                    "Code steps with a shared code library and sandboxed Python."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={31}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"History (SCD 2)"}</b>
                <p>
                  {
                    "Every version of changing rows with valid-from and valid-to."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={14}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Rolling aggregates"}</b>
                <p>{"Day, week and month tables with a live open period."}</p>
              </div>
            </div>
          </div>
          <div className={"lx-panel"}>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={26}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Scenarios"}</b>
                <p>
                  {
                    "Pipelines in dependency order with conditions, schedules and one e-mail at the end."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={32}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Freshness"}</b>
                <p>
                  {
                    "Every table against its target; stale data alerts once and shows on one board."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={25}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"One-click fixes"}</b>
                <p>
                  {
                    "Common failures come with a fix you can apply and re-run immediately."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={33}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Releases"}</b>
                <p>
                  {
                    "Versions, approvals, rollbacks and remote agents close to the data."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={34}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Needs attention"}</b>
                <p>
                  {
                    "One list and a daily summary: failures, stale tables, approvals."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={12}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Lineage and impact"}</b>
                <p>
                  {
                    "Column-level lineage and what breaks before you change a table."
                  }
                </p>
              </div>
            </div>
          </div>
          <div className={"lx-panel"}>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={15}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Experiments and AutoML"}</b>
                <p>{"Train, compare and promote models with clear metrics."}</p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={16}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Predictions in pipelines"}</b>
                <p>
                  {
                    "Scores, probabilities and explanations load as warehouse columns."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={17}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Model monitoring"}</b>
                <p>
                  {
                    "Input drift and score drift with alerts when a model goes stale."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={23}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"AI enrich"}</b>
                <p>
                  {
                    "Sentiment, categories, summaries and extracted fields as columns."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={29}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Knowledge banks"}</b>
                <p>
                  {
                    "Ask your documents; answers cite numbered passages or say they can't."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={21}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Ask your data"}</b>
                <p>
                  {
                    "Plain-English questions answered only by approved queries, with charts."
                  }
                </p>
              </div>
            </div>
          </div>
          <div className={"lx-panel"}>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={35}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Git per project"}</b>
                <p>
                  {
                    "Commit, push, pull and branch designs with any HTTPS Git service."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={34}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Discussions and inbox"}</b>
                <p>
                  {
                    "Comment on any pipeline, model or bank and mention colleagues."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={31}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Plugins"}</b>
                <p>
                  {
                    "Install step templates and Python modules your team shares."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={36}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Projects"}</b>
                <p>
                  {
                    "Group work by team; focus lists and permissions per project."
                  }
                </p>
              </div>
            </div>
          </div>
          <div className={"lx-panel"}>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={28}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Users and roles"}</b>
                <p>
                  {
                    "Local accounts or single sign-on, with role-based permissions."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={2}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Sensitive columns"}</b>
                <p>
                  {"Masked for everyone except people allowed to see them."}
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={37}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Audit trail"}</b>
                <p>
                  {
                    "Every deploy, run, approval and setting change is recorded."
                  }
                </p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={4}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Organisation settings"}</b>
                <p>{"Name, logo, regional defaults and the sign-in notice."}</p>
              </div>
            </div>
            <div className={"lx-feature"}>
              <span className={"lx-fi"}>
                <PublicIcon
                  kind={10}
                  className={"ico"}
                  width={"18"}
                  height={"18"}
                  viewBox={"0 0 24 24"}
                  fill={"none"}
                  stroke={"currentColor"}
                  strokeWidth={"1.8"}
                  strokeLinecap={"round"}
                  strokeLinejoin={"round"}
                  aria-hidden={"true"}
                />
              </span>
              <div>
                <b>{"Multi-tenant hosting"}</b>
                <p>{"One installation can serve several organisations."}</p>
              </div>
            </div>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section lx-alt"} id={"rules"}>
        <div className={"lx-head reveal"}>
          <span className={"lx-kicker"}>{"Safeguards"}</span>{" "}
          <h2>{"The rules the platform never bends"}</h2>
        </div>{" "}
        <div className={"lx-guards"}>
          <div className={"reveal"} style={{ "--d": "0ms" } as CSSProperties}>
            <PublicIcon
              kind={38}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"AI never runs SQL"}</b>
            <span>
              {
                "AI drafts designs, labels text and routes questions to approved queries. Every query that runs was written and approved by people."
              }
            </span>
          </div>
          <div className={"reveal"} style={{ "--d": "60ms" } as CSSProperties}>
            <PublicIcon
              kind={21}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"Evidence before AI"}</b>
            <span>
              {
                "Profiles, value overlap and row counts come first; AI suggestions sit next to the evidence and can be rejected."
              }
            </span>
          </div>
          <div className={"reveal"} style={{ "--d": "120ms" } as CSSProperties}>
            <PublicIcon
              kind={2}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"Secrets stay with you"}</b>
            <span>
              {
                "Passwords and keys are encrypted on your servers and never sent to the browser or the AI."
              }
            </span>
          </div>
          <div className={"reveal"} style={{ "--d": "180ms" } as CSSProperties}>
            <PublicIcon
              kind={24}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"All-or-nothing loads"}</b>
            <span>
              {
                "Each load is one transaction, checked by rules and reconciliation before it commits."
              }
            </span>
          </div>
          <div className={"reveal"} style={{ "--d": "240ms" } as CSSProperties}>
            <PublicIcon
              kind={5}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"Versioned and audited"}</b>
            <span>
              {
                "Every design compiles into a checksummed version; every deploy and run is in the audit trail."
              }
            </span>
          </div>
          <div className={"reveal"} style={{ "--d": "300ms" } as CSSProperties}>
            <PublicIcon
              kind={28}
              className={"ico"}
              width={"22"}
              height={"22"}
              viewBox={"0 0 24 24"}
              fill={"none"}
              stroke={"currentColor"}
              strokeWidth={"1.8"}
              strokeLinecap={"round"}
              strokeLinejoin={"round"}
              aria-hidden={"true"}
            />
            <b>{"Four eyes when it matters"}</b>
            <span>
              {
                "Deploys to QA and Production can require a second person's approval."
              }
            </span>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section lx-numbers"}>
        <div className={"reveal"}>
          <b data-count={"17"}>{"17"}</b>
          <span>{"source and destination types"}</span>
        </div>{" "}
        <div className={"reveal"} style={{ "--d": "80ms" } as CSSProperties}>
          <b data-count={site.stepKinds}>{site.stepKinds ?? "…"}</b>
          <span>{"kinds of pipeline step, each can be described to AI"}</span>
        </div>{" "}
        <div className={"reveal"} style={{ "--d": "160ms" } as CSSProperties}>
          <b data-count={"0"}>{"0"}</b>
          <span>{"lines of SQL written and run by AI"}</span>
        </div>{" "}
        <div className={"reveal"} style={{ "--d": "240ms" } as CSSProperties}>
          <b data-count={"100"} data-suffix={"%"}>
            {"100%"}
          </b>
          <span>{"of loads versioned, checked and audited"}</span>
        </div>
      </section>{" "}
      <section className={"lx-section lx-prompts reveal"}>
        <h2>{"What will you load first?"}</h2>{" "}
        <div className={"lx-prompt-list"}>
          <a className={"lx-prompt"} href={"/login"}>
            {"Keep the sales dashboard up to date every morning."}
          </a>
          <a className={"lx-prompt"} href={"/login"}>
            {"Turn our monthly Excel workbook into one clean table."}
          </a>
          <a className={"lx-prompt"} href={"/login"}>
            {"Sync orders from Odoo into the warehouse every hour."}
          </a>
          <a className={"lx-prompt"} href={"/login"}>
            {"Flag customers whose payments are overdue."}
          </a>
          <a className={"lx-prompt"} href={"/login"}>
            {"Recover failed nightly loads with a suggested fix."}
          </a>
          <a className={"lx-prompt"} href={"/login"}>
            {"Answer questions about residences in plain English."}
          </a>
        </div>
      </section>{" "}
      <section className={"lx-cta reveal"}>
        <div>
          <h2>{"Ready to load your first dataset?"}</h2>{" "}
          <p>
            {
              "Sign in, pick your tables and get a working, scheduled warehouse load in minutes."
            }
          </p>
        </div>{" "}
        <a className="btn" href={site.authenticated ? "/quick-load" : "/login"}>
          {site.authenticated ? "Start a quick load" : "Sign in to start"}
        </a>
      </section>
    </main>
  );
}
