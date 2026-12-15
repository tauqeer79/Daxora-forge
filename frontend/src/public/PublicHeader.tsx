import { PublicIcon } from "./Icons";
import type { CSSProperties } from "react";
import type { Site } from "./Site";
export function PublicHeader({ site }: { site: Site }) {
  return (
    <header className={"pn"}>
      <a className={"brand"} href={"/"}>
        <img
          className={"brand-tile"}
          src={"img/favicon.svg"}
          alt={""}
          width={"34"}
          height={"34"}
        />
        <em className={"wm"}>
          {"Daxora "}
          <b>{"ETL"}</b>
        </em>
      </a>{" "}
      <input
        type={"checkbox"}
        id={"pn-open"}
        className={"pn-toggle"}
        aria-label={"Menu"}
      />{" "}
      <label htmlFor={"pn-open"} className={"pn-burger"} aria-hidden={"true"}>
        <i></i>
        <i></i>
        <i></i>
      </label>{" "}
      <nav className={"pn-menu"} aria-label={"Site"}>
        <a href={"/#inside"}>{"Platform"}</a> <a href={"/#ai"}>{"AI"}</a>{" "}
        <div className={"pn-dd"}>
          <button
            type={"button"}
            className={"pn-dd-btn"}
            aria-haspopup={"true"}
          >
            {"Solutions "}
            <PublicIcon
              kind={39}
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
          </button>{" "}
          <div className={"pn-panel pn-two"}>
            <div>
              <span className={"pn-group"}>{"Outcomes"}</span>
              <a className={"pn-item"} href={"/#trust"}>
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
                <span>
                  <b>{"Load and clean data"}</b>
                  <small>{"Any source to a scheduled, checked load"}</small>
                </span>
              </a>
              <a className={"pn-item"} href={"/#how"}>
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
                <span>
                  <b>{"Build a warehouse"}</b>
                  <small>{"Star, snowflake or one wide table"}</small>
                </span>
              </a>
              <a className={"pn-item"} href={"/#inside"}>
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
                <span>
                  <b>{"Predict and forecast"}</b>
                  <small>{"AutoML, scoring and drift alerts"}</small>
                </span>
              </a>
              <a className={"pn-item"} href={"/#ai"}>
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
                <span>
                  <b>{"Answer in plain English"}</b>
                  <small>{"Ask your data, grounded in approved queries"}</small>
                </span>
              </a>
            </div>{" "}
            <div>
              <span className={"pn-group"}>{"Industries"}</span>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Finance"}
              </a>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Healthcare"}
              </a>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Retail"}
              </a>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Education"}
              </a>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Government"}
              </a>
              <a className={"pn-item pn-plain"} href={"/#uses"}>
                {"Energy"}
              </a>
            </div>
          </div>
        </div>{" "}
        <a href={"/#integrations"}>{"Integrations"}</a>{" "}
        <a href={"/#rules"}>{"Security"}</a>{" "}
        <a href={"/pricing"}>{"Pricing"}</a>{" "}
        <div className={"pn-dd"}>
          <button
            type={"button"}
            className={"pn-dd-btn"}
            aria-haspopup={"true"}
          >
            {"Learn "}
            <PublicIcon
              kind={39}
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
          </button>{" "}
          <div className={"pn-panel"}>
            <a className={"pn-item"} href={"/#how"}>
              <PublicIcon
                kind={18}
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
              <span>
                <b>{"How it works"}</b>
                <small>{"Four steps from tables to a warehouse"}</small>
              </span>
            </a>
            <a className={"pn-item"} href={"/#ai"}>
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
              <span>
                <b>{"AI demos"}</b>
                <small>{"See prompts turn into pipelines"}</small>
              </span>
            </a>
            <a className={"pn-item"} href={"/#uses"}>
              <PublicIcon
                kind={13}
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
              <span>
                <b>{"Use cases"}</b>
                <small>{"What teams load first"}</small>
              </span>
            </a>
            <a className={"pn-item"} href={"/#rules"}>
              <PublicIcon
                kind={3}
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
              <span>
                <b>{"Security"}</b>
                <small>{"The rules the platform never bends"}</small>
              </span>
            </a>
            <a className={"pn-item"} href={"/guide"}>
              <PublicIcon
                kind={5}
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
              <span>
                <b>{"Guide"}</b>
                <small>{"Step-by-step help inside the app"}</small>
              </span>
            </a>
            <a className={"pn-item"} href={"/pricing#contact"}>
              <PublicIcon
                kind={6}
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
              <span>
                <b>{"Contact sales"}</b>
                <small>{"Enterprise plans and on-premises setup"}</small>
              </span>
            </a>
          </div>
        </div>{" "}
        <div className="pn-cta">
          {site.authenticated ? (
            <a className="btn lx-primary" href="/overview">
              Open workspace
            </a>
          ) : (
            <>
              <a className="pn-login" href="/login">
                Log in
              </a>
              <a className="btn lx-primary" href="/login">
                Start free
              </a>
            </>
          )}
        </div>
      </nav>
    </header>
  );
}
