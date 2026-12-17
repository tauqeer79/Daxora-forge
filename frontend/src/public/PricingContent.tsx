import { PagedTable } from "../PagedTable";
import { PublicIcon } from "./Icons";
import type { CSSProperties } from "react";
import type { Site } from "./Site";
export function PricingContent({ site }: { site: Site }) {
  return (
    <main>
      {" "}
      <section className={"pr-hero"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"Pricing"}</span>{" "}
          <h1>{"Start now. Scale when you're ready."}</h1>{" "}
          <p>
            {
              "Every plan starts with a 7-day free trial. No credit card needed."
            }
          </p>
        </div>{" "}
        <input
          type={"radio"}
          name={"pr-bill"}
          id={"pr-monthly"}
          className={"pr-r"}
          defaultChecked
        />{" "}
        <input
          type={"radio"}
          name={"pr-bill"}
          id={"pr-annual"}
          className={"pr-r"}
        />{" "}
        <div className={"pr-switch"} role={"group"} aria-label={"Billing"}>
          <label htmlFor={"pr-monthly"}>{"Monthly"}</label>{" "}
          <label htmlFor={"pr-annual"}>
            {"Annual "}
            <em>{"2 months free"}</em>
          </label>
        </div>{" "}
        <div className={"pr-plans"}>
          <article className={"pr-plan"}>
            <h2>{"Starter"}</h2>{" "}
            <p className={"pr-for"}>
              {
                "For one builder and small projects moving to a managed workspace."
              }
            </p>
            <div className={"pr-price pr-m"}>
              <b>{"$29"}</b>
              <span>{"/ month"}</span>
            </div>{" "}
            <div className={"pr-price pr-a"}>
              <b>{"$24"}</b>
              <span>{"/ month, billed yearly"}</span>
            </div>{" "}
            <p className={"pr-plus"}>{"+ $0.50 per CPU-hour"}</p>
            <a className={"btn lx-ghost"} href={"/login"}>
              {"Start free"}
            </a>{" "}
            <p className={"pr-note"}>{"Cancel or switch anytime."}</p>{" "}
            <ul>
              <li>
                <PublicIcon
                  kind={24}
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
                {" 1 developer seat"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" 1 development environment"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Managed schedules, alerts and monitoring"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Quick load and the visual designer"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" 50 AI credits a month"}
              </li>
            </ul>
          </article>
          <article className={"pr-plan pr-featured"}>
            <span className={"pr-tag"}>{"Most popular"}</span>
            <h2>{"Team"}</h2>{" "}
            <p className={"pr-for"}>
              {
                "For teams running production loads with shared controls and AI-assisted operations."
              }
            </p>
            <div className={"pr-price pr-m"}>
              <b>{"$100"}</b>
              <span>{"/ month"}</span>
            </div>{" "}
            <div className={"pr-price pr-a"}>
              <b>{"$83"}</b>
              <span>{"/ month, billed yearly"}</span>
            </div>{" "}
            <p className={"pr-plus"}>{"+ $0.50 per CPU-hour"}</p>
            <a className={"btn lx-primary"} href={"/login"}>
              {"Get Team"}
            </a>{" "}
            <p className={"pr-note"}>{"No annual contract required."}</p>{" "}
            <ul>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Up to 10 developer seats"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" 1 environment included, add more"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Approvals, deployments and Git"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Column lineage and impact analysis"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" 250 shared AI credits a month"}
              </li>
            </ul>
          </article>
          <article className={"pr-plan"}>
            <h2>{"Enterprise"}</h2>{" "}
            <p className={"pr-for"}>
              {
                "For organisations that need their own deployment, governance and support."
              }
            </p>
            <div className={"pr-price"}>
              <b>{"Custom"}</b>
            </div>{" "}
            <p className={"pr-plus"}>{"Contracted rates"}</p>
            <a className={"btn lx-ghost"} href={"#contact"}>
              {"Contact sales"}
            </a>{" "}
            <p className={"pr-note"}>{"Annual contract."}</p>{" "}
            <ul>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Private cloud and on-premises options"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Single sign-on and custom security controls"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Multi-tenant hosting"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Dedicated onboarding and support"}
              </li>
              <li>
                <PublicIcon
                  kind={24}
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
                {" Service level agreement"}
              </li>
            </ul>
          </article>
        </div>
      </section>{" "}
      <section className={"lx-section pr-section"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"At a glance"}</span>{" "}
          <h2>{"Seats, environments, AI and compute"}</h2>
        </div>{" "}
        <div className="pr-table-wrap" role="region" tabIndex={0} aria-label="Plan limits comparison">
          <PagedTable className={"pr-table"}>
            <thead>
              <tr>
                <th></th>
                <th>{"Starter"}</th>
                <th>{"Team"}</th>
                <th>{"Enterprise"}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <th scope={"row"}>{"Developer seats"}</th>
                <td>{"1"}</td>
                <td>{"Up to 10"}</td>
                <td>{"Unlimited by contract"}</td>
              </tr>
              <tr>
                <th scope={"row"}>{"Environments"}</th>
                <td>{"1 development"}</td>
                <td>{"1 included, add more"}</td>
                <td>{"Custom private options"}</td>
              </tr>
              <tr>
                <th scope={"row"}>{"AI credits"}</th>
                <td>{"50 a month"}</td>
                <td>{"250 shared a month"}</td>
                <td>{"Custom prepaid"}</td>
              </tr>
              <tr>
                <th scope={"row"}>{"Additional compute"}</th>
                <td>{"Pay as you go"}</td>
                <td>{"Pay as you go or prepaid"}</td>
                <td>{"Contracted rates"}</td>
              </tr>
              <tr>
                <th scope={"row"}>{"Billing"}</th>
                <td>{"Monthly or annual"}</td>
                <td>{"Monthly or annual"}</td>
                <td>{"Annual contract"}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
      </section>{" "}
      <section className={"lx-section lx-alt pr-section"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"Compare plans"}</span>{" "}
          <h2>{"Everything in each plan"}</h2>
        </div>{" "}
        <div className="pr-table-wrap" role="region" tabIndex={0} aria-label="Plan features comparison">
          <PagedTable className={"pr-table pr-matrix"}>
            <thead>
              <tr>
                <th></th>
                <th>{"Starter"}</th>
                <th>{"Team"}</th>
                <th>{"Enterprise"}</th>
              </tr>
            </thead>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Building"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Quick load"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Visual pipeline designer"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"SQL and Python steps"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Notebooks"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Data integrations"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Databases, files and APIs"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Change capture"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Custom connector plug-ins"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Orchestration"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Schedules and backfills"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Run forms and scenarios"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Runtime agents next to your data"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Data quality"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Rules and quarantine"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Freshness and schema drift alerts"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Reconciliation"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Warehouse"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Star, snowflake or one wide table"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Rolling aggregates"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Machine learning"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"AutoML training"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Predictions inside pipelines"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Model and drift monitoring"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"AI"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Draft steps and pipelines from words"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Ask your data"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Charts and dashboards from a question"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Bring your own LLM"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Lineage and collaboration"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Column lineage and impact"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Projects, review and Git"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Governance and security"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Roles and audit log"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Single sign-on"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Compliance reports"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Multi-tenant hosting"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
            <tbody>
              <tr className={"pr-group"}>
                <th colSpan={4}>{"Support"}</th>
              </tr>
              <tr>
                <th scope={"row"}>{"Guide and e-mail support"}</th>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Priority support"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
              <tr>
                <th scope={"row"}>{"Dedicated onboarding and SLA"}</th>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-no"}
                    role={"img"}
                    aria-label={"Not included"}
                  >
                    {"–"}
                  </span>
                </td>
                <td>
                  <span
                    className={"pr-yes"}
                    role={"img"}
                    aria-label={"Included"}
                  >
                    <PublicIcon
                      kind={24}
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
                  </span>
                </td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
      </section>{" "}
      <section className={"lx-section pr-section"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"Add-ons"}</span>{" "}
          <h2>{"Pay only for what you use beyond the plan"}</h2>
        </div>{" "}
        <div className={"pr-addons"}>
          <div className={"pr-addon"}>
            <PublicIcon
              kind={23}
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
            <b>{"AI credits"}</b>
            <span>{"$0.12 per credit"}</span>
            <p>
              {
                "Used when you ask AI to draft steps, build charts or answer questions beyond the monthly allowance."
              }
            </p>
          </div>
          <div className={"pr-addon"}>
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
            <b>{"Compute"}</b>
            <span>{"$0.50 per CPU-hour"}</span>
            <p>
              {
                "Managed compute for pipeline runs on Starter and Team, pay as you go or prepaid."
              }
            </p>
          </div>
          <div className={"pr-addon"}>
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
            <b>{"Environments"}</b>
            <span>{"On Team"}</span>
            <p>{"Add test and production environments when you need them."}</p>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section lx-alt pr-section"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"Deployment"}</span>{" "}
          <h2>{"Run it where your data has to stay"}</h2>
        </div>{" "}
        <div className={"pr-addons"}>
          <div className={"pr-addon"}>
            <PublicIcon
              kind={4}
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
            <b>{"Managed"}</b>
            <span>{"All plans"}</span>
            <p>{"We run the platform; you connect sources and build."}</p>
          </div>
          <div className={"pr-addon"}>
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
            <b>{"Your cloud"}</b>
            <span>{"Enterprise"}</span>
            <p>{"Runs in your own cloud account, with secrets kept there."}</p>
          </div>
          <div className={"pr-addon"}>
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
            <b>{"On-premises"}</b>
            <span>{"Enterprise"}</span>
            <p>{"Runs on your servers, next to data that cannot leave."}</p>
          </div>
        </div>
      </section>{" "}
      <section className={"lx-section pr-section"}>
        <div className={"lx-head"}>
          <span className={"lx-kicker"}>{"Questions"}</span>{" "}
          <h2>{"Pricing questions"}</h2>
        </div>{" "}
        <div className={"pr-faq"}>
          <details>
            <summary>{"How does the free trial work?"}</summary>
            <p>
              {
                "Every plan starts with a 7-day free trial and no credit card. At the end you choose a plan or stop."
              }
            </p>
          </details>
          <details>
            <summary>{"What is an AI credit?"}</summary>
            <p>
              {
                "A credit is used each time the platform calls the AI, for example to draft a pipeline step or answer a question."
              }
            </p>
          </details>
          <details>
            <summary>{"What counts as a CPU-hour?"}</summary>
            <p>
              {
                "One processor core running a pipeline for one hour on managed compute."
              }
            </p>
          </details>
          <details>
            <summary>{"Can I change plans later?"}</summary>
            <p>
              {
                "Yes. Starter and Team are monthly or annual with no long contract, so you can upgrade or switch anytime."
              }
            </p>
          </details>
          <details>
            <summary>{"Can it run on our own servers?"}</summary>
            <p>
              {
                "Yes, on the Enterprise plan, in your own cloud account or fully on-premises."
              }
            </p>
          </details>
        </div>
      </section>{" "}
      <section className={"lx-cta"} id={"contact"}>
        <div>
          <h2>{"Need Enterprise or on-premises?"}</h2>{" "}
          <p>
            {
              "Tell us your sources, data volumes and where the platform must run, and we will shape a plan with you."
            }
          </p>
        </div>{" "}
        <a
          className={"btn"}
          href={
            site.contactEmail
              ? "mailto:" +
                site.contactEmail +
                "?subject=Daxora%20ETL%20Enterprise"
              : "/login"
          }
        >
          {"Contact sales"}
        </a>
      </section>
    </main>
  );
}
