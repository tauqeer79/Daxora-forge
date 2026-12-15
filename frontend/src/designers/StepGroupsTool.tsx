import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { useAction } from "./CatalogShared";
import type { Step } from "./pipelineGraph";

export function StepGroupsTool({
  pipelineId,
  revision,
  steps,
  branchId,
  dirty,
  append,
}: {
  pipelineId: string;
  revision: string;
  steps: Step[];
  branchId?: string;
  dirty: boolean;
  append: (s: Step[]) => void;
}) {
  const a = useAction(),
    [name, rename] = useState(""),
    [description, describe] = useState(""),
    [checked, check] = useState<string[]>([]),
    [selected, select] = useState("");
  const q = useQuery({
    queryKey: ["designer-step-groups"],
    queryFn: () =>
      api<{
        items: {
          id: string;
          name: string;
          updatedAt: string;
          description: string;
          version: number;
        }[];
      }>("/engineering/groups"),
  });
  return (
    <details>
      <summary>{t("Reusable step groups")}</summary>
      <fieldset disabled={a.busy}>
        <label>
          {t("Saved group")}
          <select value={selected} onChange={(e) => select(e.target.value)}>
            <option value="">{t("Choose")}</option>
            {q.data?.items.map((g) => (
              <option key={g.id} value={g.id}>
                {g.name} {t("· v")}
                {g.version}
              </option>
            ))}
          </select>
        </label>
        <button
          disabled={!selected}
          onClick={() =>
            a.run(async () => {
              const copies = await api<Step[]>(
                "/engineering/groups/" + selected + "/instantiate",
              );
              append(copies);
              a.notify(
                t("Group inserted. Save the pipeline to keep these steps."),
              );
            })
          }
        >
          {t("Insert group")}
        </button>
      </fieldset>
      {steps.length > 0 && (
        <fieldset disabled={dirty || a.busy}>
          <legend>{t("Create group from saved steps")}</legend>
          {steps.map((s) => (
            <label key={s.id}>
              <input
                type="checkbox"
                checked={checked.includes(s.id)}
                onChange={(e) =>
                  check(
                    e.target.checked
                      ? [...checked, s.id]
                      : checked.filter((id) => id !== s.id),
                  )
                }
              />
              {s.name}
            </label>
          ))}
          <label>
            {t("Group name")}
            <input value={name} onChange={(e) => rename(e.target.value)} />
          </label>
          <label>
            {t("Group description")}
            <input
              value={description}
              onChange={(e) => describe(e.target.value)}
            />
          </label>
          <button
            disabled={!name.trim() || !checked.length}
            onClick={() =>
              a.run(async () => {
                const saved = await api<{ id: string }>(
                  "/engineering/groups",
                  "POST",
                  {
                    pipelineId,
                    revision,
                    branchId,
                    steps: checked,
                    name,
                    description,
                  },
                );
                await q.refetch();
                select(saved.id);
                check([]);
                rename("");
                describe("");
                a.notify(t("Group saved."));
              })
            }
          >
            {t("Save step group")}
          </button>
          {selected && (
            <details>
              <summary>{t("Replace existing group steps")}</summary>
              <p>
                {t(
                  "Saving creates a new group version. Pipelines keep the previous steps until updated.",
                )}
              </p>
              <button
                disabled={!checked.length}
                onClick={() =>
                  a.run(async () => {
                    const g = q.data?.items.find(
                      (item) => item.id === selected,
                    );
                    if (!g) return;
                    await api("/engineering/groups", "POST", {
                      pipelineId,
                      revision,
                      branchId,
                      steps: checked,
                      name: g.name,
                      description: g.description,
                      groupId: g.id,
                      groupRevision: g.updatedAt,
                    });
                    await q.refetch();
                    check([]);
                    a.notify(t("Group version saved."));
                  })
                }
              >
                {t("Save new group version")}
              </button>
            </details>
          )}
        </fieldset>
      )}
      {(a.error || q.error) && (
        <p role="alert">{(a.error ?? q.error)?.message}</p>
      )}
      {a.message && <p role="status">{a.message}</p>}
    </details>
  );
}
