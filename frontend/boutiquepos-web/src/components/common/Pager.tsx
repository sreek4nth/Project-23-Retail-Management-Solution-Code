// W1 slice 5b-1: Previous / Next buttons for lists that load one page at a time.
interface Props {
  page: number;
  totalPages: number;
  totalCount: number;
  onChange: (page: number) => void;
}

export default function Pager({ page, totalPages, totalCount, onChange }: Props) {
  return (
    <nav className="rms-pager" aria-label="Pages">
      <span className="rms-muted">Page {page} of {totalPages} ({totalCount} in total)</span>
      <button type="button" className="rms-button" disabled={page <= 1} onClick={() => onChange(page - 1)}>
        Previous
      </button>
      <button type="button" className="rms-button" disabled={page >= totalPages} onClick={() => onChange(page + 1)}>
        Next
      </button>
    </nav>
  );
}