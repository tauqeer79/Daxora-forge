import type { CSSProperties } from "react";
import type { Site } from "./Site";
export function PublicFooter({ site }: { site: Site }) {
  return (
    <footer className={"pf"}>
      <div className={"pf-top"}>
        <div className={"pf-brand"}>
          <a className={"brand"} href={"/"}>
            <img
              className={"brand-tile"}
              src={"img/favicon.svg"}
              alt={""}
              width={"30"}
              height={"30"}
            />
            <em className={"wm"}>
              {"Daxora "}
              <b>{"ETL"}</b>
            </em>
          </a>{" "}
          <p>
            {
              "From raw data to trusted answers. Secrets stay encrypted on your servers, and AI never runs SQL."
            }
          </p>
        </div>
        <div className={"pf-col"}>
          <span>{"Product"}</span>
          <a href={"/#inside"}>{"Platform"}</a>
          <a href={"/#ai"}>{"AI"}</a>
          <a href={"/#integrations"}>{"Integrations"}</a>
          <a href={"/pricing"}>{"Pricing"}</a>
        </div>
        <div className={"pf-col"}>
          <span>{"Solutions"}</span>
          <a href={"/#trust"}>{"Load and clean data"}</a>
          <a href={"/#how"}>{"Build a warehouse"}</a>
          <a href={"/#inside"}>{"Predict and forecast"}</a>
          <a href={"/#uses"}>{"Use cases"}</a>
        </div>
        <div className={"pf-col"}>
          <span>{"Learn"}</span>
          <a href={"/#how"}>{"How it works"}</a>
          <a href={"/guide"}>{"Guide"}</a>
          <a href={"/#rules"}>{"Security"}</a>
        </div>
        <div className={"pf-col"}>
          <span>{"Company"}</span>
          <a href={"/pricing#contact"}>{"Contact sales"}</a>
          <a href={"/login"}>{"Log in"}</a>
        </div>
      </div>{" "}
      <div className={"pf-bottom"}>
        <span>
          © {new Date().getUTCFullYear()} {site.organization || "Daxora ETL"}
        </span>{" "}
        <span>{"English · more languages coming"}</span>
      </div>
    </footer>
  );
}
