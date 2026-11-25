import { useCallback, useEffect, useRef, useState, type FormEvent, type KeyboardEvent } from "react";
import { createPortal } from "react-dom";
import {
  useBroadcastRecipients, useBroadcasts, useSendBroadcast, useCannedMessages, useConversations, useDriverSearch, useMarkMessagesRead, useMessageThread, useSendMessage, useUnreadMessages,
} from "../api/hooks";
import { useMessageEvents } from "../api/live";
import type { BroadcastAudience, DriverMessage, MessageDriver } from "../api/types";
import { dateTime, time } from "../format";
import { Dialog } from "./Dialog";
import { useToast } from "./Toast";

import { t } from "../i18n";

/** Which conversation to show; rideId = the message is about that ride (opened from ride details). */
export interface MessagesTarget { driverId?: number; rideId?: number | null; broadcast?: boolean }

const openers = new Set<(target: MessagesTarget) => void>();

/** Opens the messages panel of this window, optionally on one driver (car popup, ride details). */
export function openMessages(target: MessagesTarget = {}) {
  openers.forEach(o => o(target));
}

const MAX_LENGTH = 500;

/** Today = time only, else date + time. */
const when = (iso: string) => new Date(iso).toDateString() === new Date().toDateString() ? time(iso) : dateTime(iso);

const driverLabel = (d: Pick<MessageDriver, "name" | "surname" | "driverNumber">) =>
  `${d.name} ${d.surname}${d.driverNumber ? ` (${d.driverNumber})` : ""}`;

/**
 * Header button with the number of unread driver messages; opens the messages panel (user's choices: one conversation
 * per driver, quick texts, open from the map / ride details). A new driver message shows a toast unless its
 * conversation is open.
 */
export function MessagesButton() {
  const unread = useUnreadMessages();
  const toast = useToast();
  const [target, setTarget] = useState<MessagesTarget | null>(null);
  const shown = useRef<number | undefined>(undefined);
  shown.current = target?.driverId;

  useEffect(() => {
    const open = (next: MessagesTarget) => setTarget(next);
    openers.add(open);
    return () => { openers.delete(open); };
  }, []);

  const onMessage = useCallback((m: DriverMessage) => {
    if (m.direction === "FromDriver" && shown.current !== m.driverId)
      toast(t("✉ {driver}: {text}", { driver: m.driverName, text: m.text.length > 80 ? m.text.slice(0, 80) + "…" : m.text }));
  }, [toast]);
  useMessageEvents(onMessage);

  const n = unread.data?.count ?? 0;
  return (
    <>
      <button type="button" className={`messages-btn${n ? " unread" : ""}`} onClick={() => setTarget({})}
        title={n ? t("Unread driver messages: {n}", { n }) : t("Messages with drivers")}>
        ✉ {t("Messages")}{n > 0 && <b className="count">{n}</b>}
      </button>
      {target && createPortal(
        <MessagesDialog target={target} onSelect={setTarget} onClose={() => setTarget(null)} />, document.body)}
    </>
  );
}

function MessagesDialog({ target, onSelect, onClose }: {
  target: MessagesTarget; onSelect: (t: MessagesTarget) => void; onClose: () => void;
}) {
  const conversations = useConversations(true);
  const [search, setSearch] = useState("");
  const found = useDriverSearch(search);

  // Esc closes this panel only (not the ride dialog under it)
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === "Escape") { e.stopPropagation(); onClose(); }
  };
  const pick = (driverId: number) => { onSelect({ driverId }); setSearch(""); };

  return (
    <Dialog label={t("Messages")} onBackdrop={onClose}>
      <div className="messages" onKeyDown={onKeyDown}>
        <div className="panel-head messages-head">
          <h2>{t("Messages")}</h2>
          <button className="icon" onClick={onClose} aria-label={t("Close")}>×</button>
        </div>
        <div className="messages-body">
          <nav className="msg-list" aria-label={t("Conversations")}>
            <input type="search" value={search} onChange={e => setSearch(e.target.value)} placeholder={t("Find a driver…")}
              aria-label={t("Find a driver…")} />
            <button type="button" className={`msg-broadcast-btn${target.broadcast ? " selected" : ""}`} onClick={() => { onSelect({ broadcast: true }); setSearch(""); }}>
              📢 {t("Message to many drivers")}
            </button>
            {search.trim().length >= 2 ? (
              <ul>
                {(found.data?.items ?? []).filter(d => d.active).map(d => (
                  <li key={d.id}><button type="button" onClick={() => pick(d.id)}>{driverLabel(d)}</button></li>
                ))}
                {found.data && found.data.items.length === 0 && <li className="muted small">{t("No drivers found")}</li>}
              </ul>
            ) : (
              <ul>
                {(conversations.data ?? []).map(c => (
                  <li key={c.driver.id}>
                    <button type="button" className={c.driver.id === target.driverId ? "selected" : ""} onClick={() => pick(c.driver.id)}>
                      <span className="msg-list-top">
                        <b>{driverLabel(c.driver)}</b>
                        {c.unread > 0 && <span className="count">{c.unread}</span>}
                        <span className="muted small">{when(c.last.sentAt)}</span>
                      </span>
                      <span className="msg-list-text muted small">{c.last.direction === "ToDriver" ? "↗ " : ""}{c.last.text}</span>
                    </button>
                  </li>
                ))}
                {conversations.data?.length === 0 && <li className="muted small">{t("No messages yet. Find a driver to write to.")}</li>}
              </ul>
            )}
          </nav>
          {target.broadcast ? <BroadcastView /> : target.driverId != null
            ? <Thread key={target.driverId} driverId={target.driverId} rideId={target.rideId ?? null}
                onClearRide={() => onSelect({ driverId: target.driverId })} />
            : <p className="msg-empty muted">{t("Pick a conversation or find a driver.")}</p>}
        </div>
      </div>
    </Dialog>
  );
}

function Thread({ driverId, rideId, onClearRide }: { driverId: number; rideId: number | null; onClearRide: () => void }) {
  const thread = useMessageThread(driverId);
  const canned = useCannedMessages();
  const send = useSendMessage();
  const markRead = useMarkMessagesRead();
  const [text, setText] = useState("");
  const list = useRef<HTMLOListElement>(null);
  const input = useRef<HTMLTextAreaElement>(null);

  const messages = thread.data?.messages ?? [];
  const unread = messages.some(m => m.direction === "FromDriver" && !m.readAt);
  const { mutate: markReadNow } = markRead;
  useEffect(() => { if (unread) markReadNow(driverId); }, [unread, driverId, markReadNow]);
  useEffect(() => { list.current?.scrollTo({ top: list.current.scrollHeight }); }, [messages.length]);
  useEffect(() => { input.current?.focus(); }, []);

  function submit(e?: FormEvent) {
    e?.preventDefault();
    const value = text.trim();
    if (!value || send.isPending) return;
    send.mutate({ driverId, text: value, rideId }, { onSuccess: () => setText("") });
  }

  const d = thread.data?.driver;
  return (
    <section className="msg-thread" aria-label={d ? driverLabel(d) : t("Messages")}>
      <header className="msg-thread-head">
        {d ? <><b>{driverLabel(d)}</b>{d.vehicle && <span className="chip">{t("car {car}", { car: d.vehicle })}</span>}
          {!d.active && <span className="chip warn">{t("inactive")}</span>}</> : <span className="muted">…</span>}
      </header>
      <ol className="msg-items" ref={list}>
        {thread.data?.more && <li className="muted small msg-more">{t("Only the last {n} messages are shown.", { n: messages.length })}</li>}
        {messages.map(m => (
          <li key={m.id} className={m.direction === "ToDriver" ? "out" : "in"}>
            <div className="bubble">{m.text}</div>
            <div className="meta muted small">
              {m.direction === "ToDriver" ? m.sentBy : d?.name} · {when(m.sentAt)}
              {m.rideId != null && <> · {t("Ride #{id}", { id: m.rideId })}</>}
              {m.broadcastId != null && <> · 📢 {t("to many drivers")}</>}
            </div>
          </li>
        ))}
        {thread.isSuccess && messages.length === 0 && <li className="muted small msg-more">{t("No messages with this driver yet.")}</li>}
      </ol>
      <form className="msg-compose" onSubmit={submit}>
        {rideId != null && (
          <p className="msg-ride small">{t("About ride #{id}", { id: rideId })}
            <button type="button" className="icon small" onClick={onClearRide} aria-label={t("Not about this ride")}>×</button></p>
        )}
        {(canned.data?.length ?? 0) > 0 && (
          <div className="msg-canned" aria-label={t("Predefined messages")}>
            {canned.data!.map(c => (
              <button key={c.id} type="button" className="small" onClick={() => { setText(c.text); input.current?.focus(); }}>{c.text}</button>
            ))}
          </div>
        )}
        <div className="msg-compose-row">
          <textarea ref={input} value={text} maxLength={MAX_LENGTH} rows={2} placeholder={t("Message to the driver…")}
            aria-label={t("Message to the driver…")} onChange={e => setText(e.target.value)}
            onKeyDown={e => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); submit(); } }} />
          <button type="submit" className="primary" disabled={!text.trim() || send.isPending}>{t("Send")}</button>
        </div>
        <p className="muted small msg-hint">{t("Enter sends, Shift+Enter starts a new line.")} {text.length > MAX_LENGTH - 50 && `${text.length}/${MAX_LENGTH}`}</p>
      </form>
    </section>
  );
}

/**
 * One message to many drivers (user's request): drivers working now (cars online in the car feed) or every active
 * driver. Each driver gets their own copy; the list shows the earlier ones with how many drivers read them.
 */
function BroadcastView() {
  const broadcasts = useBroadcasts();
  const recipients = useBroadcastRecipients();
  const canned = useCannedMessages();
  const send = useSendBroadcast();
  const [text, setText] = useState("");
  const [audience, setAudience] = useState<BroadcastAudience>("Working");
  const input = useRef<HTMLTextAreaElement>(null);
  const list = useRef<HTMLOListElement>(null);
  const items = [...(broadcasts.data ?? [])].reverse();
  useEffect(() => { list.current?.scrollTo({ top: list.current.scrollHeight }); }, [items.length]);
  useEffect(() => { input.current?.focus(); }, []);

  const r = recipients.data;
  const count = audience === "All" ? r?.all : r?.working ?? undefined;
  const workingDown = r != null && !r.feedOk;
  useEffect(() => { if (workingDown) setAudience("All"); }, [workingDown]);

  function submit(e?: FormEvent) {
    e?.preventDefault();
    const value = text.trim();
    if (!value || send.isPending || !count) return;
    send.mutate({ text: value, audience }, { onSuccess: () => setText("") });
  }

  return (
    <section className="msg-thread" aria-label={t("Message to many drivers")}>
      <header className="msg-thread-head"><b>📢 {t("Message to many drivers")}</b></header>
      <ol className="msg-items" ref={list}>
        {items.map(b => (
          <li key={b.id} className="out">
            <div className="bubble">{b.text}</div>
            <div className="meta muted small">
              {b.audience === "All" ? t("All drivers") : t("Working drivers")} · {t("{read} of {n} read", { read: b.read, n: b.recipients })} · {b.sentBy} · {when(b.sentAt)}
            </div>
          </li>
        ))}
        {broadcasts.isSuccess && items.length === 0 && <li className="muted small msg-more">{t("No messages to many drivers yet.")}</li>}
      </ol>
      <form className="msg-compose" onSubmit={submit}>
        <div className="msg-audience" role="radiogroup" aria-label={t("Send to")}>
          <label><input type="radio" name="audience" checked={audience === "Working"} disabled={workingDown}
            onChange={() => setAudience("Working")} /> {t("Working drivers")} {r?.working != null && <span className="muted">({r.working})</span>}</label>
          <label><input type="radio" name="audience" checked={audience === "All"} onChange={() => setAudience("All")} />
            {" "}{t("All drivers")} {r && <span className="muted">({r.all})</span>}</label>
          {workingDown && <span className="warn small">{t("Car feed down: working drivers not known")}</span>}
        </div>
        <p className="muted small msg-hint">{t("Working = drivers of the cars online on the map right now.")}</p>
        {(canned.data?.length ?? 0) > 0 && (
          <div className="msg-canned" aria-label={t("Predefined messages")}>
            {canned.data!.map(c => (
              <button key={c.id} type="button" className="small" onClick={() => { setText(c.text); input.current?.focus(); }}>{c.text}</button>
            ))}
          </div>
        )}
        <div className="msg-compose-row">
          <textarea ref={input} value={text} maxLength={MAX_LENGTH} rows={2} placeholder={t("Message to the drivers…")}
            aria-label={t("Message to the drivers…")} onChange={e => setText(e.target.value)}
            onKeyDown={e => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); submit(); } }} />
          <button type="submit" className="primary" disabled={!text.trim() || send.isPending || !count}>
            {t("Send to {n} drivers", { n: count ?? 0 })}
          </button>
        </div>
      </form>
    </section>
  );
}
