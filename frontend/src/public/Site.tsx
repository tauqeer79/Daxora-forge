import { useEffect, useRef } from "react";
import { useQuery } from "@tanstack/react-query";
import { HomeContent } from "./HomeContent";
import { PricingContent } from "./PricingContent";
import { Announcement } from "./Announcement";
import { PublicHeader } from "./PublicHeader";
import { PublicFooter } from "./PublicFooter";
export type Site = {
  version?: string;
  stepKinds?: number;
  authenticated: boolean;
  organization: string;
  contactEmail: string;
};
export function PublicSite({ pricing }: { pricing: boolean }) {
  const root = useRef<HTMLDivElement>(null);
  const q = useQuery({
    queryKey: ["public-site"],
    queryFn: async () => {
      const r = await fetch("/api/frontend/site", {
        credentials: "same-origin",
        cache: "no-store",
      });
      if (!r.ok) throw Error("Unable to load site settings.");
      return (await r.json()) as Site;
    },
  });
  const site: Site = q.data ?? {
    authenticated: false,
    organization: "Daxora ETL",
    contactEmail: "",
  };
  useEffect(() => {
    const content = root.current;
    if (
      !content ||
      matchMedia("(prefers-reduced-motion: reduce)").matches ||
      typeof IntersectionObserver === "undefined"
    )
      return;
    const observer = new IntersectionObserver((entries) => {
      for (const entry of entries)
        if (entry.isIntersecting) {
          entry.target.classList.add("seen");
          observer.unobserve(entry.target);
        }
    });
    const targets = content.querySelectorAll(".reveal");
    targets.forEach((el) => observer.observe(el));
    document.documentElement.classList.add("reveal-on");
    return () => {
      observer.disconnect();
      document.documentElement.classList.remove("reveal-on");
    };
  }, [pricing]);
  return (
    <div ref={root}>
      <Announcement site={site} />
      <PublicHeader site={site} />
      {pricing ? <PricingContent site={site} /> : <HomeContent site={site} />}
      <PublicFooter site={site} />
    </div>
  );
}
