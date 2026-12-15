import { useState } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import { api } from "./api";

type Entry = {
  id: string;
  text: string;
  author: string;
  createdAt: string;
  resolvedBy?: string;
};
type Thread = { first: Entry; replies: Entry[]; resolved: boolean };
type Edit = { id?: string; threadId?: string; text: string };

export function Discussion({ kind, id }: { kind: string; id: string }) {
  const { t } = useTranslation();
  const root = "/discussion/" + kind + "/" + id;
  const threads = useQuery({
    queryKey: ["discussion", kind, id],
    queryFn: () => api<{ threads: Thread[]; me: string; admin: boolean }>(root),
  });
  const [edit, setEdit] = useState<Edit>({ text: "" });
  const [deletion, setDeletion] = useState<string>();
  const action = useMutation({
    mutationFn: (fn: () => Promise<unknown>) => fn(),
    onSuccess: async () => {
      setEdit({ text: "" });
      setDeletion(undefined);
      await threads.refetch();
    },
  });
  function entry(c: Entry) {
    const mine = c.author.toLowerCase() === threads.data?.me?.toLowerCase();
    return (
      <article>
        <b>{c.author}</b>{" "}
        <time dateTime={c.createdAt}>
          {new Date(c.createdAt).toLocaleString()}
        </time>
        <p>{c.text}</p>
        {mine && (
          <button onClick={() => setEdit({ id: c.id, text: c.text })}>
            {t("Edit")}
          </button>
        )}
        {(mine || threads.data?.admin) && (
          <button onClick={() => setDeletion(c.id)}>{t("Delete")}</button>
        )}
        {deletion === c.id && (
          <div>
            <button
              disabled={action.isPending}
              onClick={() =>
                action.mutate(() => api(root + "/" + c.id, "DELETE"))
              }
            >
              {t("Confirm delete")}
            </button>
            <button onClick={() => setDeletion(undefined)}>
              {t("Cancel")}
            </button>
          </div>
        )}
      </article>
    );
  }
  return (
    <section id="discussion" className="card disc">
      <h2>{t("Discussion")}</h2>
      <form
        onSubmit={(e) => {
          e.preventDefault();
          action.mutate(() =>
            api(
              edit.id ? root + "/" + edit.id : root,
              edit.id ? "PUT" : "POST",
              { text: edit.text, threadId: edit.threadId ?? null },
            ),
          );
        }}
      >
        <label>
          {edit.id
            ? t("Edit comment")
            : edit.threadId
              ? t("Reply")
              : t("New discussion")}
          <textarea
            maxLength={4000}
            value={edit.text}
            onChange={(e) => setEdit({ ...edit, text: e.target.value })}
          />
        </label>
        <button disabled={!edit.text.trim() || action.isPending}>
          {edit.id
            ? t("Save")
            : edit.threadId
              ? t("Post reply")
              : t("Post comment")}
        </button>
        {(edit.id || edit.threadId) && (
          <button type="button" onClick={() => setEdit({ text: "" })}>
            {t("Cancel")}
          </button>
        )}
      </form>
      {(action.error || threads.error) && (
        <p role="alert">{(action.error ?? threads.error)?.message}</p>
      )}
      {threads.isLoading && <p role="status">{t("Loading…")}</p>}
      {threads.data?.threads.length === 0 && <p>{t("No discussion yet.")}</p>}
      {threads.data?.threads.map((thread) => (
        <div
          className={"disc-thread" + (thread.resolved ? " resolved" : "")}
          key={thread.first.id}
        >
          {entry(thread.first)}
          {thread.replies.map((c) => (
            <div className="disc-reply" key={c.id}>
              {entry(c)}
            </div>
          ))}
          <button
            onClick={() => setEdit({ threadId: thread.first.id, text: "" })}
          >
            {t("Reply")}
          </button>
          <button
            disabled={action.isPending}
            onClick={() =>
              action.mutate(() =>
                api(root + "/" + thread.first.id + "/resolve", "POST", {
                  resolved: !thread.resolved,
                }),
              )
            }
          >
            {thread.resolved ? t("Reopen") : t("Resolve")}
          </button>
        </div>
      ))}
    </section>
  );
}

