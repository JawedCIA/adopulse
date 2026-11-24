/**
 * An element's text without the help tips inside it (F-071). A tip stays in the page while closed so screen readers
 * can read it as its button's description, which puts its words in textContent; this reads what is on screen.
 */
export function visibleText(element: Element | undefined): string {
  if (element === undefined) {
    return '';
  }
  const copy = element.cloneNode(true) as Element;
  copy.querySelectorAll('[role="tooltip"]').forEach((tip) => {
    tip.remove();
  });
  return copy.textContent.replace(/\s+/g, ' ').trim();
}
