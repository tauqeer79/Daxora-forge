import type { SVGProps, ReactNode } from "react";
const shapes: Record<number, ReactNode> = {
  1: (
    <>
      <path d={"M5 12h14M13 6l6 6-6 6"}></path>
    </>
  ),
  2: (
    <>
      <rect x={"5"} y={"11"} width={"14"} height={"10"} rx={"2"}></rect>
      <path d={"M8 11V7a4 4 0 0 1 8 0v4"}></path>
    </>
  ),
  3: (
    <>
      <path d={"M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z"}></path>
      <path d={"M9 12l2 2 4-4"}></path>
    </>
  ),
  4: (
    <>
      <circle cx={"12"} cy={"12"} r={"9"}></circle>
      <path d={"M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"}></path>
    </>
  ),
  5: (
    <>
      <path
        d={"M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8z"}
      ></path>
      <path d={"M14 3v5h5"}></path>
    </>
  ),
  6: (
    <>
      <path d={"M9 2v6M15 2v6M6 8h12v3a6 6 0 0 1-12 0zM12 17v5"}></path>
    </>
  ),
  7: (
    <>
      <path
        d={"M20 11a8 8 0 0 0-14.9-3M4 4v4h4M4 13a8 8 0 0 0 14.9 3M20 20v-4h-4"}
      ></path>
    </>
  ),
  8: (
    <>
      <path d={"M13 2L4 14h7l-1 8 9-12h-7z"}></path>
    </>
  ),
  9: (
    <>
      <path d={"M16 3h5v5M4 20L21 3M21 16v5h-5M15 15l6 6M4 4l5 5"}></path>
    </>
  ),
  10: (
    <>
      <rect x={"6"} y={"6"} width={"12"} height={"12"} rx={"2"}></rect>
      <rect x={"9.5"} y={"9.5"} width={"5"} height={"5"}></rect>
      <path
        d={"M9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4"}
      ></path>
    </>
  ),
  11: (
    <>
      <rect x={"3"} y={"3"} width={"7"} height={"7"} rx={"1"}></rect>
      <rect x={"14"} y={"3"} width={"7"} height={"7"} rx={"1"}></rect>
      <rect x={"8.5"} y={"14"} width={"7"} height={"7"} rx={"1"}></rect>
      <path d={"M6.5 10v2h11v-2M12 12v2"}></path>
    </>
  ),
  12: (
    <>
      <circle cx={"5"} cy={"6"} r={"2"}></circle>
      <circle cx={"5"} cy={"18"} r={"2"}></circle>
      <circle cx={"19"} cy={"12"} r={"2"}></circle>
      <path d={"M7 6c6 0 6 6 10 6M7 18c6 0 6-6 10-6"}></path>
    </>
  ),
  13: (
    <>
      <rect x={"3"} y={"4"} width={"18"} height={"16"} rx={"2"}></rect>
      <path d={"M3 10h18M3 15h18M9 4v16"}></path>
    </>
  ),
  14: (
    <>
      <path d={"M18 5H6l6 7-6 7h12"}></path>
    </>
  ),
  15: (
    <>
      <path
        d={
          "M9 3h6M10 3v6L4 19a1.5 1.5 0 0 0 1.3 2h13.4a1.5 1.5 0 0 0 1.3-2L14 9V3"
        }
      ></path>
      <path d={"M7 15h10"}></path>
    </>
  ),
  16: (
    <>
      <path d={"M3 17l6-6 4 4 8-8"}></path>
      <path d={"M15 7h6v6"}></path>
    </>
  ),
  17: (
    <>
      <path d={"M3 12h4l3-8 4 16 3-8h4"}></path>
    </>
  ),
  18: (
    <>
      <rect x={"3"} y={"4"} width={"18"} height={"13"} rx={"2"}></rect>
      <path d={"M8 21h8M12 17v4M7 12l2-3 3 4 2-2 3 2"}></path>
    </>
  ),
  19: (
    <>
      <ellipse cx={"12"} cy={"5"} rx={"8"} ry={"3"}></ellipse>
      <path d={"M4 5v14c0 1.7 3.6 3 8 3s8-1.3 8-3V5"}></path>
      <path d={"M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3"}></path>
    </>
  ),
  20: (
    <>
      <path d={"M4 20V10M10 20V4M16 20v-7M22 20H2"}></path>
    </>
  ),
  21: (
    <>
      <circle cx={"11"} cy={"11"} r={"7"}></circle>
      <path d={"M20 20l-4-4"}></path>
    </>
  ),
  22: (
    <>
      <path d={"M12 16V4M7 9l5-5 5 5M4 20h16"}></path>
    </>
  ),
  23: (
    <>
      <path d={"M12 3l2 5 5 2-5 2-2 5-2-5-5-2 5-2z"}></path>
      <path d={"M19 15l.8 2 2 .8-2 .8-.8 2-.8-2-2-.8 2-.8z"}></path>
    </>
  ),
  24: (
    <>
      <path d={"M5 12l5 5 9-10"}></path>
    </>
  ),
  25: (
    <>
      <path
        d={
          "M14.7 6.3a4 4 0 0 0 5 5L21 13l-8 8-3-3 1.3-1.3a4 4 0 0 0-5-5L3 10l3-3z"
        }
        transform={"scale(.92) translate(1 1)"}
      ></path>
    </>
  ),
  26: (
    <>
      <rect x={"2"} y={"9"} width={"6"} height={"6"} rx={"1"}></rect>
      <rect x={"16"} y={"3"} width={"6"} height={"6"} rx={"1"}></rect>
      <rect x={"16"} y={"15"} width={"6"} height={"6"} rx={"1"}></rect>
      <path d={"M8 12h4m0 0V6h4m-4 6v6h4"}></path>
    </>
  ),
  27: (
    <>
      <path
        d={
          "M9 4a3 3 0 0 0-3 3 3 3 0 0 0-2 5 3 3 0 0 0 2 5 3 3 0 0 0 6 1V5a3 3 0 0 0-3-1z"
        }
      ></path>
      <path
        d={"M15 4a3 3 0 0 1 3 3 3 3 0 0 1 2 5 3 3 0 0 1-2 5 3 3 0 0 1-6 1"}
      ></path>
    </>
  ),
  28: (
    <>
      <circle cx={"9"} cy={"8"} r={"3.5"}></circle>
      <path d={"M2 20c0-3.5 3-6 7-6s7 2.5 7 6"}></path>
      <path d={"M16 4.5a3.5 3.5 0 0 1 0 7M22 20c0-3-2-5.2-5-5.8"}></path>
    </>
  ),
  29: (
    <>
      <path d={"M4 4h10a4 4 0 0 1 4 4v12H8a4 4 0 0 1-4-4z"}></path>
      <path d={"M4 16a4 4 0 0 1 4-4h10"}></path>
    </>
  ),
  30: (
    <>
      <path d={"M8 7l-5 5 5 5M16 7l5 5-5 5M14 4l-4 16"}></path>
    </>
  ),
  31: (
    <>
      <path d={"M12 3l9 5-9 5-9-5z"}></path>
      <path d={"M3 13l9 5 9-5"}></path>
    </>
  ),
  32: (
    <>
      <circle cx={"12"} cy={"12"} r={"9"}></circle>
      <path d={"M12 7v5l3 2"}></path>
    </>
  ),
  33: (
    <>
      <path d={"M5 15c-1.5 1.5-2 5-2 5s3.5-.5 5-2"}></path>
      <path d={"M9 15l-3-3c1.5-4 5-8 13-9-1 8-5 11.5-9 13z"}></path>
      <circle cx={"14.5"} cy={"9.5"} r={"1.5"}></circle>
    </>
  ),
  34: (
    <>
      <path d={"M6 8a6 6 0 1 1 12 0c0 7 3 8 3 8H3s3-1 3-8"}></path>
      <path d={"M10 20a2 2 0 0 0 4 0"}></path>
    </>
  ),
  35: (
    <>
      <path d={"M6 3v6a6 6 0 0 0 6 6h6M15 12l3 3-3 3"}></path>
    </>
  ),
  36: (
    <>
      <path
        d={
          "M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2.5h8.5A1.5 1.5 0 0 1 21 9v9.5a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 18.5z"
        }
      ></path>
    </>
  ),
  37: (
    <>
      <path d={"M9 6h12M9 12h12M9 18h12"}></path>
      <circle cx={"4.5"} cy={"6"} r={"1"}></circle>
      <circle cx={"4.5"} cy={"12"} r={"1"}></circle>
      <circle cx={"4.5"} cy={"18"} r={"1"}></circle>
    </>
  ),
  38: (
    <>
      <path d={"M6 6l12 12M18 6L6 18"}></path>
    </>
  ),
  39: (
    <>
      <path d={"M6 9l6 6 6-6"}></path>
    </>
  ),
};
export function PublicIcon({
  kind,
  ...props
}: SVGProps<SVGSVGElement> & { kind: number }) {
  return <svg {...props}>{shapes[kind]}</svg>;
}
