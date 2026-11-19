import { useCallback, useState } from "react";
import { api } from "../api/client";
import { useCallEvents, type CallEvent, type LiveCall } from "../api/live";
import { useToast } from "./Toast";

import { t } from "../i18n";
interface Props {
  /** Opens the new-order dialog for the call. Returns false when an order is being typed (the card then stays). */
  onOpen: (call: LiveCall) => boolean;
}

/**
 * Ringing calls from the phone system (top right of the call center). A card disappears when someone picks up or
 * the caller hangs up. When the phone system says this dispatcher picked up, the order form opens by itself;
 * a click on the card does the same by hand (and marks the call as answered by this user).
 */
export function IncomingCalls({ onOpen }: Props) {
  const toast = useToast();
  const [calls, setCalls] = useState<(LiveCall & { mine?: boolean })[]>([]);

  const remove = (callId: number) => setCalls(list => list.filter(c => c.callId !== callId));

  const onEvent = useCallback((e: CallEvent) => {
    switch (e.type) {
      case "incoming":
        setCalls(list => (list.some(c => c.callId === e.call.callId) ? list : [...list, e.call]));
        break;
      case "answered":
        // picked up on this dispatcher's phone
        if (onOpen(e.call)) remove(e.call.callId);
        else {
          setCalls(list => [...list.filter(c => c.callId !== e.call.callId), { ...e.call, mine: true }]);
          toast(t("Call answered: finish the open order, then click the call card"), "warning");
        }
        break;
      case "taken":
        setCalls(list => list.filter(c => c.callId !== e.callId || c.mine));
        break;
      case "ended":
        setCalls(list => list.filter(c => c.callId !== e.callId || c.mine));
        break;
    }
  }, [onOpen, toast]);
  useCallEvents(onEvent);

  async function take(call: LiveCall & { mine?: boolean }) {
    if (!call.mine) await api(`/api/calls/${call.callId}/answer`, { method: "POST" }).catch(() => undefined);
    if (onOpen(call)) remove(call.callId);
    else toast(t("Finish or cancel the open order first"), "warning");
  }

  if (calls.length === 0) return null;
  return (
    <div className="incoming-calls" role="alert">
      {calls.map(c => {
        const who = c.caller.client?.name ?? c.caller.company?.name ?? c.caller.label;
        return (
          <button key={c.callId} className={`incoming-call${c.mine ? " mine" : ""}`} onClick={() => take(c)}
            title={t("Open a new order for this call")}>
            <span className="ring">📞</span>
            <span>
              <b>{c.caller.phone === "ANONYMOUS" ? t("Hidden number") : c.caller.phone}</b>
              {who && <> · {who}</>}
              {c.caller.client?.isVip && <span className="chip vip">{t("VIP")}</span>}
              {c.caller.client?.isBlocked && <span className="chip danger">{t("Blocked")}</span>}
              <br />
              <small className="muted">
                {c.mine ? t("Answered by you") : c.caller.isKnown ? t("{n} calls", { n: c.caller.callCount }) : t("New caller")} {t("· click to take")}
              </small>
            </span>
          </button>
        );
      })}
    </div>
  );
}
