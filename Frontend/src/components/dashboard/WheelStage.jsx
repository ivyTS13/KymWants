import FortuneWheel from "../FortuneWheel";
import { UtensilsIcon } from "../icons/UiIcons";

export default function WheelStage({
  wheelDishes,
  onWinnerSelected,
  mobileView,
  wheelRef,
  avoidRecentRepeats = true,
  onToggleAvoidRecentRepeats,
  historyCount = 0,
  onOpenRecentMeals,
  onOpenGroupRoom,
}) {
  return (
    <div
      className={`flex-1 flex flex-col items-center justify-center p-6 sm:p-8 relative overflow-y-auto bg-gradient-to-b from-white/40 to-earth-beige/20 ${
        mobileView === "wheel" ? "flex" : "hidden lg:flex"
      }`}
    >
      {/* Top utility pills */}
      <div className="z-10 flex flex-wrap items-center justify-center gap-2 mb-4">
        {onToggleAvoidRecentRepeats && (
          <label className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-white/85 border border-earth-rust/15 text-[11px] font-semibold text-earth-maroon cursor-pointer shadow-xs">
            <input
              type="checkbox"
              checked={avoidRecentRepeats}
              onChange={(e) => onToggleAvoidRecentRepeats(e.target.checked)}
              className="rounded border-earth-rust/40 text-earth-rust focus:ring-earth-rust"
            />
            <span>Avoid recent repeats</span>
          </label>
        )}

        {onOpenRecentMeals && (
          <button
            type="button"
            onClick={onOpenRecentMeals}
            className="px-3 py-1 rounded-full bg-white/85 border border-earth-rust/15 text-[11px] font-bold text-earth-maroon hover:text-earth-rust transition-colors shadow-xs"
          >
            Recent Meals ({historyCount})
          </button>
        )}

        {onOpenGroupRoom && (
          <button
            type="button"
            onClick={onOpenGroupRoom}
            className="px-3 py-1 rounded-full bg-earth-rust/10 border border-earth-rust/20 text-[11px] font-bold text-earth-rust hover:bg-earth-rust hover:text-white transition-colors shadow-xs"
          >
            Join Group Room
          </button>
        )}
      </div>

      {wheelDishes.length > 0 ? (
        <div className="z-10 flex flex-col items-center w-full max-w-lg">
          <div className="text-center mb-6">
            <h2 className="text-xl sm:text-2xl font-extrabold text-earth-maroon tracking-tight font-display">
              What should we eat?
            </h2>
            <p className="text-earth-maroon/70 text-xs mt-1">
              {wheelDishes.length}{" "}
              {wheelDishes.length === 1 ? "dish" : "dishes"} on the wheel right
              now
            </p>
          </div>

          <FortuneWheel
            ref={wheelRef}
            dishes={wheelDishes}
            onWinnerSelected={onWinnerSelected}
          />
        </div>
      ) : (
        <div className="z-10 flex flex-col items-center justify-center text-center max-w-sm p-8 bg-white/80 backdrop-blur-md rounded-3xl border border-earth-rust/15 shadow-sm">
          <div className="w-14 h-14 rounded-2xl bg-earth-rust/10 text-earth-rust flex items-center justify-center mb-3.5 border border-earth-rust/15">
            <UtensilsIcon className="w-6 h-6" />
          </div>
          <h3 className="font-extrabold text-earth-maroon text-base mb-1 tracking-tight">
            No dishes on the tray
          </h3>
          <p className="text-earth-maroon/65 text-xs leading-relaxed">
            Select dishes from your saved collections or write a quick menu on
            the left to spin the wheel!
          </p>
        </div>
      )}
    </div>
  );
}
