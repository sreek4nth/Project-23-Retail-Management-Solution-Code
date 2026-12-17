// W1 slice 5a: the server returns at most this many results (SearchSellableProducts_Handler.MaxResults).
export const SEARCH_RESULT_LIMIT = 50;

// Tells the user that the list may not be complete.
export default function SearchLimitNote({ count }: { count: number }) {
  if (count < SEARCH_RESULT_LIMIT) return null;
  return (
    <p className="rms-muted" role="status">
      Showing the first {SEARCH_RESULT_LIMIT} results. Type more letters to find other items.
    </p>
  );
}