import Modal from "../ui/Modal";
import { UtensilsIcon, TrashIcon } from "../icons/UiIcons";

export default function RecentMealsModal({
  isOpen,
  onClose,
  history = [],
  onDeleteEntry,
}) {
  return (
    <Modal
      isOpen={isOpen}
      onClose={onClose}
      title="Recent Meals"
      icon={<UtensilsIcon className="w-3.5 h-3.5" />}
      maxWidth="max-w-md"
      ariaLabelledBy="recent-meals-title"
    >
      <div className="px-6 py-4 max-h-[60vh] overflow-y-auto">
        {history.length === 0 ? (
          <p className="text-xs text-earth-maroon/65 text-center py-6">
            No accepted meals yet. Spin the wheel and click &ldquo;Sounds Great,
            Let&apos;s Eat&rdquo; to log your picks!
          </p>
        ) : (
          <ul className="space-y-2">
            {history.map((entry) => (
              <li
                key={entry.id}
                className="flex items-center justify-between gap-3 bg-earth-beige/35 border border-earth-rust/15 rounded-2xl px-3.5 py-2.5"
              >
                <div className="min-w-0">
                  <p className="text-xs font-bold text-earth-maroon truncate">
                    {entry.dishName}
                  </p>
                  <p className="text-[10px] text-earth-maroon/60 mt-0.5">
                    {entry.categoryName ? `${entry.categoryName} · ` : ""}
                    {new Date(entry.acceptedAtUtc).toLocaleDateString()}
                  </p>
                </div>
                {onDeleteEntry && (
                  <button
                    type="button"
                    aria-label={`Remove ${entry.dishName} from history`}
                    onClick={() => onDeleteEntry(entry.id)}
                    className="w-7 h-7 rounded-full bg-white text-earth-maroon/60 hover:text-red-600 hover:bg-red-50 flex items-center justify-center border border-earth-rust/15 shrink-0 transition-colors"
                  >
                    <TrashIcon className="w-3.5 h-3.5" />
                  </button>
                )}
              </li>
            ))}
          </ul>
        )}
      </div>
    </Modal>
  );
}
