import { BookMenuIcon } from "../icons/UiIcons";

export default function SharedCollectionsSidebar({
  isLoading,
  sharedCollections = [],
  onSelectCollection,
  onForkCollection,
  isAuthenticated = false,
}) {
  if (isLoading) {
    return (
      <div className="flex flex-col gap-2.5">
        {[1, 2, 3].map((n) => (
          <div
            key={n}
            className="h-16 rounded-2xl bg-earth-beige/50 animate-pulse border border-earth-rust/10"
          />
        ))}
      </div>
    );
  }

  if (sharedCollections.length === 0) {
    return (
      <div className="text-center font-medium text-earth-maroon/65 p-8 text-xs leading-relaxed bg-white/60 rounded-3xl border border-earth-rust/10">
        No public collections have been shared yet. Edit any of your collections
        and turn on &ldquo;Share publicly&rdquo; to publish it here!
      </div>
    );
  }

  return (
    <div
      role="tabpanel"
      id="panel-shared"
      aria-labelledby="tab-shared"
      className="flex flex-col gap-2.5"
    >
      {sharedCollections.map((col) => (
        <div
          key={col.id}
          className="p-3.5 rounded-2xl border border-earth-rust/15 bg-white shadow-xs hover:border-earth-rust/40 hover:shadow-sm transition-all flex items-center justify-between gap-2"
        >
          <button
            type="button"
            onClick={() => onSelectCollection(col)}
            className="flex items-center gap-3 min-w-0 flex-1 text-left"
          >
            <div className="w-9 h-9 rounded-xl bg-earth-rust/10 text-earth-rust flex items-center justify-center shrink-0 border border-earth-rust/15">
              <BookMenuIcon className="w-4 h-4" />
            </div>
            <div className="min-w-0">
              <span className="block font-bold text-earth-maroon text-sm tracking-tight truncate">
                {col.name}
              </span>
              <span className="block text-[11px] text-earth-maroon/60 truncate">
                by {col.userName} · {col.dishes?.length || 0} dishes
              </span>
            </div>
          </button>

          {isAuthenticated && onForkCollection && (
            <button
              type="button"
              onClick={() => onForkCollection(col.id)}
              className="shrink-0 text-[11px] font-bold px-2.5 py-1 rounded-full bg-earth-beige/70 hover:bg-earth-rust hover:text-white text-earth-maroon transition-colors border border-earth-rust/15"
            >
              Save copy
            </button>
          )}
        </div>
      ))}
    </div>
  );
}
