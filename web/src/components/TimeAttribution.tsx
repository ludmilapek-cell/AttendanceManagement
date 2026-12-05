/** Credits the external providers that every punch time comes from (time.now asks for a link back). */
export function TimeAttribution() {
  return (
    <footer className="attribution">
      Official time: <a href="https://timeapi.io" target="_blank" rel="noreferrer">timeapi.io</a>
      {' · '}
      <a href="https://time.now" target="_blank" rel="noreferrer">time.now</a>
    </footer>
  );
}
