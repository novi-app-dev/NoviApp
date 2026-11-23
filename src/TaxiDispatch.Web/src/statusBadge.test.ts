import { describe, expect, it } from "vitest";
import { rideStatusId, statusColors, statusName } from "./components/StatusBadge";

describe("ride status rows (ride_statuses)", () => {
  it("maps ride statuses like the API (RideStatusInfo.IdFor)", () => {
    expect(rideStatusId("Ordered", false)).toBe(0);
    expect(rideStatusId("Assigning", true)).toBe(1);
    expect(rideStatusId("Deleted", true)).toBe(8);
    expect(rideStatusId("Assigned", true)).toBe(2);
    expect(rideStatusId("PickedUp", true)).toBe(3);
    expect(rideStatusId("Completed", true)).toBe(4);
    expect(rideStatusId("NoShow", true)).toBe(5);
    expect(rideStatusId("Cancelled", true)).toBe(6);
    expect(rideStatusId("Cancelled", false)).toBe(7);
  });
  it("uses the table name, the built-in label until it loads", () => {
    const rows = [{ id: 7, name: "Unprocessed", color: "FF4500" }];
    expect(statusName(rows, "Cancelled", false)).toBe("Unprocessed");
    expect(statusName(undefined, "Cancelled", false)).toBe("Cancelled");
  });
  it("picks readable text on the colour", () => {
    expect(statusColors("FFFFFF")).toEqual({ background: "#FFFFFF", color: "#111" });
    expect(statusColors("000000")).toEqual({ background: "#000000", color: "#fff" });
  });
});
