import { PublicIcon } from "./Icons";
import type { CSSProperties } from "react";
import type { Site } from "./Site";
export function Announcement({ site }: { site: Site }) {
  return (
    <a className={"pn-bar"} href={"/#ai"}>
      <b>{"New"}</b>
      {
        " Describe a pipeline in one sentence and AI drafts every step. See how "
      }
      <PublicIcon
        kind={1}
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
    </a>
  );
}
