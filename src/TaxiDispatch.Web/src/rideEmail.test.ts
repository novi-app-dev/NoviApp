import { describe, expect, it } from "vitest";
import { latestPerRecipient, rideEmailText } from "./components/RideEmail";
import type { RideEmail } from "./api/types";

const base: RideEmail = {
  id: 1, status: "Pending", toAddress: "hotel@example.com", language: "sl", attempts: 0, lastError: null,
  createdAt: "2026-12-09T08:00:00Z", sentAt: null, nextAttemptAt: "2026-12-09T08:00:00Z", automatic: true, createdBy: null,
  recipient: "Company",
};

describe("rideEmailText", () => {
  it("says when nothing was sent", () => {
    expect(rideEmailText(undefined)).toBe("No email to the company yet");
    expect(rideEmailText(undefined, "AppUser")).toBe("No email to the app user yet");
  });
  it("shows a mail on its way", () => expect(rideEmailText(base)).toBe("Email to hotel@example.com is being sent"));
  it("shows a retry with the error", () =>
    expect(rideEmailText({ ...base, attempts: 2, lastError: "timeout" }))
      .toBe("Email to hotel@example.com not sent yet, trying again (timeout)"));
  it("shows a failure", () =>
    expect(rideEmailText({ ...base, status: "Failed", attempts: 5, lastError: "Not a valid email address: x" }))
      .toBe("Email to hotel@example.com failed: Not a valid email address: x"));
  it("shows when it was sent", () =>
    expect(rideEmailText({ ...base, status: "Sent", sentAt: "2026-12-09T08:01:00Z" })).toMatch(/^Email to hotel@example\.com sent /));
});

describe("latestPerRecipient", () => {
  it("keeps the newest email of the company and of the app user", () => {
    // the API lists newest first
    const emails: RideEmail[] = [
      { ...base, id: 4, recipient: "AppUser", toAddress: "ana@example.com" },
      { ...base, id: 3, recipient: "Company" },
      { ...base, id: 2, recipient: "AppUser", toAddress: "old@example.com" },
      { ...base, id: 1, recipient: "Company" },
    ];
    const latest = latestPerRecipient(emails);
    expect(latest.AppUser?.id).toBe(4);
    expect(latest.Company?.id).toBe(3);
    expect(latestPerRecipient([{ ...base, id: 9 }]).AppUser).toBeUndefined();
  });
});
