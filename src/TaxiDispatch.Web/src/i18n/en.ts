import type { Dictionary } from "./index";

// English needs only the texts with plural forms; every other English text is its own key.
const en: Dictionary = {
  "(in {n} d)": { one: "(in {n} day)", other: "(in {n} d)" },
  "(expired {n} d ago)": { one: "(expired {n} day ago)", other: "(expired {n} d ago)" },
  "Documents expired or expiring within {n} days": { one: "Documents expired or expiring within {n} day", other: "Documents expired or expiring within {n} days" },
  "{n} calls": { one: "{n} call", other: "{n} calls" },
  "{n} corners": { one: "{n} corner", other: "{n} corners" },
  "{n} documents": { one: "{n} document", other: "{n} documents" },
  "{n} passengers": { one: "{n} passenger", other: "{n} passengers" },
  "{n} ratings": { one: "{n} rating", other: "{n} ratings" },
  "{n} rides": { one: "{n} ride", other: "{n} rides" },
  "{n} seats": { one: "{n} seat", other: "{n} seats" },
  "{count} rides": { one: "{count} ride", other: "{count} rides" },
  "Total ({n} rides)": { one: "Total ({n} ride)", other: "Total ({n} rides)" },
  "{n} stands (address areas) · click one to open it": { one: "{n} stand (address area) · click it to open it", other: "{n} stands (address areas) · click one to open it" },
  "{n} zones · click one to open it": { one: "{n} zone · click it to open it", other: "{n} zones · click one to open it" },
  "{phone} ({n} calls) assigned": { one: "{phone} ({n} call) assigned", other: "{phone} ({n} calls) assigned" },
  "{calls} calls, {rides} rides · first call {first} · last call {last}": {
    one: "{calls} call, {rides} rides · first call {first} · last call {last}",
    other: "{calls} calls, {rides} rides · first call {first} · last call {last}",
  },
  "Phone": "Phone",
  "App": "App",
  "Web": "Web",
  "{n} stops": { one: "{n} stop", other: "{n} stops" },
  "{n} extra stops": { one: "{n} extra stop", other: "{n} extra stops" },
  "{n} cars": { one: "{n} car", other: "{n} cars" },
  "{n} without price": { one: "{n} without price", other: "{n} without price" },
  "Send to {n} drivers": { one: "Send to {n} driver", other: "Send to {n} drivers" },
  "Message sent to {n} drivers": { one: "Message sent to {n} driver", other: "Message sent to {n} drivers" },
};
export default en;
