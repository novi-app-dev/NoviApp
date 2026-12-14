import { useEffect, useState, type FormEvent } from "react";
import { CheckField, FormActions, TextField } from "./fields";
import { useOne, useWrite } from "./useCrud";
import { api } from "../api/client";
import { useToast } from "../components/Toast";
import { t } from "../i18n";

type Channel = "Telegram" | "Whatsapp" | "Viber";
interface ChatBot {
  channel: Channel; enabled: boolean; hasToken: boolean; hasAppSecret: boolean; phoneNumberId: string | null;
  botName: string | null; lastError: string | null; webhookUrl: string | null; verifyToken: string | null; polling: boolean;
  updatedAt: string | null;
}

const NAMES: Record<Channel, string> = { Telegram: "Telegram", Whatsapp: "WhatsApp", Viber: "Viber" };

/** Chat bots customers order a taxi from (admin System settings, admins only): one box per platform. */
export function ChatBotsForm() {
  const bots = useOne<ChatBot[]>("/api/settings/bots");
  return (
    <div className="record">
      <div className="record-head"><h2>{t("Chat bots")}</h2></div>
      <p className="muted">
        {t("Customers order a taxi by chatting with the bot: phone number, pickup, destination, confirm. Only rides for right now, no pre-booking. In the chat they get the car, its arrival, the price and a rating request.")}
      </p>
      {(bots.data ?? []).map(b => <ChatBotBox key={b.channel} bot={b} onChanged={() => bots.refetch()} />)}
    </div>
  );
}

function ChatBotBox({ bot, onChanged }: { bot: ChatBot; onChanged: () => void }) {
  const write = useWrite();
  const toast = useToast();
  const [enabled, setEnabled] = useState(bot.enabled);
  const [token, setToken] = useState("");
  const [appSecret, setAppSecret] = useState("");
  const [phoneNumberId, setPhoneNumberId] = useState(bot.phoneNumberId ?? "");
  const [connecting, setConnecting] = useState(false);
  useEffect(() => {
    setEnabled(bot.enabled); setToken(""); setAppSecret(""); setPhoneNumberId(bot.phoneNumberId ?? "");
  }, [bot]);
  const whatsApp = bot.channel === "Whatsapp";

  function submit(e: FormEvent) {
    e.preventDefault();
    write.run(`/api/settings/bots/${bot.channel.toLowerCase()}`, "PUT", {
      enabled,
      token: token.trim() === "" ? null : token.trim(),
      appSecret: appSecret.trim() === "" ? null : appSecret.trim(),
      phoneNumberId: whatsApp ? phoneNumberId : null,
    }, t("{name} bot saved", { name: NAMES[bot.channel] })).catch(() => {});
  }

  async function connect() {
    setConnecting(true);
    try {
      const r = await api<ChatBot>(`/api/settings/bots/${bot.channel.toLowerCase()}/connect`, { method: "POST" });
      if (r.lastError) toast(r.lastError, "error");
      else toast(t("{name} bot connected", { name: NAMES[bot.channel] }), "success");
      onChanged();
    } catch (err) {
      toast((err as Error).message, "error");
    } finally {
      setConnecting(false);
    }
  }

  const hint = bot.channel === "Telegram"
    ? t("Create the bot with @BotFather in Telegram (/newbot) and paste its token.")
    : whatsApp
      ? t("Meta for Developers → your app → WhatsApp → API setup: the access token (a permanent one of a system user) and the phone number id; App settings → Basic: the app secret.")
      : t("Viber Admin Panel → your bot account: the token. Viber bots need Viber's commercial approval.");
  return (
    <form className="bot-box" onSubmit={submit} autoComplete="off">
      <h3>{NAMES[bot.channel]}{bot.botName && <span className="muted"> · {bot.botName}</span>}</h3>
      <p className="muted">{hint}</p>
      <CheckField label={t("Customers can order through {name}", { name: NAMES[bot.channel] })} checked={enabled} onChange={setEnabled} />
      <div className="form-grid">
        <TextField label={whatsApp ? t("Access token") : t("Bot token")} type="password" value={token} onChange={setToken}
          maxLength={500} autoComplete="new-password" placeholder={bot.hasToken ? t("Saved – empty = unchanged") : ""} />
        {whatsApp && <>
          <TextField label={t("Phone number id")} value={phoneNumberId} onChange={setPhoneNumberId} maxLength={50} />
          <TextField label={t("App secret")} type="password" value={appSecret} onChange={setAppSecret} maxLength={500}
            autoComplete="new-password" placeholder={bot.hasAppSecret ? t("Saved – empty = unchanged") : ""} />
        </>}
      </div>
      <BotStatus bot={bot} />
      <div className="bot-actions">
        <FormActions canWrite busy={write.busy} isNew={false} />
        <button type="button" disabled={connecting || !bot.hasToken} onClick={connect}
          title={t("Registers the webhook with the platform (save your changes first)")}>
          {connecting ? "…" : whatsApp ? t("Check connection") : t("Connect")}
        </button>
      </div>
    </form>
  );
}

function BotStatus({ bot }: { bot: ChatBot }) {
  const lines: string[] = [];
  if (bot.channel === "Telegram" && bot.polling)
    lines.push(t("No public HTTPS address: this server fetches the Telegram messages itself (polling)."));
  else if (!bot.webhookUrl)
    lines.push(t("Needs a public HTTPS address of this server (App:PublicUrl) for the platform's webhook."));
  return (
    <div className="bot-status">
      {lines.map(l => <p key={l} className="muted">{l}</p>)}
      {bot.channel === "Whatsapp" && bot.webhookUrl && <>
        <p className="muted">{t("Meta app → WhatsApp → Configuration → Webhook: paste this callback URL and verify token, then subscribe to messages.")}</p>
        <p><code>{bot.webhookUrl}</code></p>
        {bot.verifyToken && <p><code>{bot.verifyToken}</code></p>}
      </>}
      {bot.lastError && <p className="error">{bot.lastError}</p>}
    </div>
  );
}
