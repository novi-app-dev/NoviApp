/** Case- and accent-free text for searching ("Kärntner" = "karntner"). */
export const fold = (s: string) => s.normalize("NFD").replace(/[\u0300-\u036f]/g, "").replace(/ß/g, "ss").toLowerCase();

/** A stand / zone title matches the search box: every typed word appears in it (empty = all). */
export function areaMatches(title: string, query: string): boolean {
  const words = fold(query).split(/\s+/).filter(Boolean);
  const text = fold(title);
  return words.every(w => text.includes(w));
}

/** Most stand labels drawn at once on the map window; more would cover the map (Vienna has 372 stands). */
export const MAX_LABELS = 30;

/**
 * Which stands in view get a "NAME · n" label: all while they are few; else only those with cars waiting (if those are
 * few); else none (the outlines stay, busy ones filled darker). Zooming in brings the labels back.
 */
export function labelledStands<T>(inView: T[], hasCars: (s: T) => boolean, max = MAX_LABELS): T[] {
  if (inView.length <= max) return inView;
  const busy = inView.filter(hasCars);
  return busy.length <= max ? busy : [];
}
