/** Adds the trimmed text, unless it is empty or already there (ignoring case). */
export function withAdded(items: string[], text: string): string[] {
  const added = text.trim();
  const isKnown = items.some((item) => item.toLowerCase() === added.toLowerCase());
  return added && !isKnown ? [...items, added] : items;
}
