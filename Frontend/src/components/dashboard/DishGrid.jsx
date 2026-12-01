import { useMemo, useState } from "react";
import DraggableDishCard from "../DraggableDishCard";
import StyledSelect from "../ui/StyledSelect";
import { ArrowLeftIcon, PlusIcon } from "../icons/UiIcons";
import { getDaysSinceLastEaten } from "../../store/useSpinHistoryStore";

const EMPTY_DISHES = [];

export default function DishGrid({
  selectedCollection,
  onBack,
  onSelectAll,
  onClearAll,
  onSelectFiltered,
  isCreatingDishLoading,
  onOpenCreateDish,
  selectedDishIds,
  onToggleDish,
  onEditDish,
  onDeleteDish,
  spinHistory = [],
  boostedDishIds = [],
  onToggleBoost,
  onStartGroupRoom,
  isReadOnly = false,
  onForkCollection,
}) {
  const [categoryFilter, setCategoryFilter] = useState("all");
  const [maxPrepFilter, setMaxPrepFilter] = useState("all");
  const [priceFilter, setPriceFilter] = useState("all");
  const [copiedLink, setCopiedLink] = useState(false);

  const dishes = selectedCollection.dishes ?? EMPTY_DISHES;

  const categories = useMemo(() => {
    return Array.from(new Set(dishes.map((d) => d.categoryName).filter(Boolean)));
  }, [dishes]);

  const filteredDishes = useMemo(() => {
    return dishes.filter((d) => {
      if (categoryFilter !== "all" && d.categoryName !== categoryFilter) {
        return false;
      }
      if (maxPrepFilter !== "all") {
        const limit = Number(maxPrepFilter);
        if (!d.prepMinutes || d.prepMinutes > limit) return false;
      }
      if (priceFilter !== "all" && Number(d.priceTier) !== Number(priceFilter)) {
        return false;
      }
      return true;
    });
  }, [dishes, categoryFilter, maxPrepFilter, priceFilter]);

  const handlePickRandomFive = () => {
    if (filteredDishes.length === 0) return;
    const shuffled = [...filteredDishes].sort(() => Math.random() - 0.5);
    onSelectFiltered?.(shuffled.slice(0, 5));
  };

  const handleCopyShareLink = async () => {
    const shareUrl = `${window.location.origin}/collections/shared/${selectedCollection.id}`;
    try {
      await navigator.clipboard.writeText(shareUrl);
      setCopiedLink(true);
      setTimeout(() => setCopiedLink(false), 2000);
    } catch {
      // Clipboard blocked
    }
  };

  return (
    <div className="flex flex-col gap-3 h-full">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <button
          onClick={onBack}
          className="text-earth-rust font-bold text-xs flex items-center gap-1.5 px-3 py-1.5 bg-white border border-earth-rust/20 rounded-full shadow-xs w-fit hover:bg-earth-beige/60 transition-all"
        >
          <ArrowLeftIcon className="w-3 h-3" />
          <span>All Collections</span>
        </button>

        <div className="flex flex-wrap items-center gap-1.5">
          {selectedCollection.isShared && (
            <button
              type="button"
              onClick={handleCopyShareLink}
              className="text-[11px] font-bold px-2.5 py-1 rounded-full bg-white border border-earth-rust/20 text-earth-maroon hover:text-earth-rust transition-colors shadow-xs"
            >
              {copiedLink ? "Copied!" : "Share link"}
            </button>
          )}
          {isReadOnly && onForkCollection && (
            <button
              type="button"
              onClick={() => onForkCollection(selectedCollection.id)}
              className="text-[11px] font-bold px-2.5 py-1 rounded-full bg-white border border-earth-rust/25 text-earth-rust hover:bg-earth-rust hover:text-white transition-colors shadow-xs"
            >
              Save copy
            </button>
          )}
          {onStartGroupRoom && dishes.length > 0 && (
            <button
              type="button"
              onClick={() => onStartGroupRoom(selectedCollection)}
              className="text-[11px] font-bold px-2.5 py-1 rounded-full bg-earth-rust/10 border border-earth-rust/20 text-earth-rust hover:bg-earth-rust hover:text-white transition-colors shadow-xs"
            >
              Group poll
            </button>
          )}
        </div>
      </div>

      <div className="bg-white p-3.5 rounded-2xl border border-earth-rust/15 shadow-xs flex flex-col gap-2.5">
        <div className="flex justify-between items-center gap-2">
          <div className="min-w-0">
            <h3 className="font-extrabold text-earth-maroon text-sm tracking-tight truncate">
              {selectedCollection.name}
            </h3>
            <p className="text-[11px] text-earth-maroon/60 mt-0.5">
              Created by {selectedCollection.userName}
            </p>
          </div>

          <div className="flex items-center gap-1 shrink-0">
            <button
              onClick={onSelectAll}
              className="px-2.5 py-1 text-xs font-bold text-earth-rust bg-earth-rust/10 hover:bg-earth-rust hover:text-white rounded-full transition-all shadow-xs"
              title="Select All Dishes"
              aria-label="Select all dishes for the wheel"
            >
              <span className="text-[11px]">Select All</span>
            </button>

            {onSelectFiltered && filteredDishes.length > 5 && (
              <button
                type="button"
                onClick={handlePickRandomFive}
                className="px-2.5 py-1 text-[11px] font-bold text-earth-maroon bg-earth-beige/70 hover:bg-earth-beige rounded-full transition-all shadow-xs"
                title="Pick 5 random dishes from filtered view"
              >
                Random 5
              </button>
            )}

            <button
              onClick={onClearAll}
              className="px-2.5 py-1 text-xs font-medium text-earth-maroon/60 bg-earth-beige/60 hover:bg-earth-beige hover:text-earth-maroon rounded-full transition-all shadow-xs border border-earth-rust/15"
              title="Unselect All Dishes"
              aria-label="Unselect all dishes"
            >
              <span className="text-[11px]">Clear</span>
            </button>
          </div>
        </div>

        {/* Styled Filter Bar */}
        {dishes.length > 0 && (
          <div className="flex flex-wrap gap-1.5 pt-1.5 border-t border-earth-rust/10">
            {categories.length > 1 && (
              <StyledSelect
                size="sm"
                ariaLabel="Filter by category"
                value={categoryFilter}
                onChange={setCategoryFilter}
                options={[
                  { value: "all", label: "All Categories" },
                  ...categories.map((c) => ({ value: c, label: c })),
                ]}
              />
            )}

            <StyledSelect
              size="sm"
              ariaLabel="Filter by prep time"
              value={maxPrepFilter}
              onChange={setMaxPrepFilter}
              options={[
                { value: "all", label: "Any Time" },
                { value: "15", label: "<= 15 min" },
                { value: "30", label: "<= 30 min" },
              ]}
            />

            <StyledSelect
              size="sm"
              ariaLabel="Filter by price tier"
              value={priceFilter}
              onChange={setPriceFilter}
              options={[
                { value: "all", label: "Any $" },
                { value: "1", label: "$" },
                { value: "2", label: "$$" },
                { value: "3", label: "$$$" },
              ]}
            />
          </div>
        )}
      </div>

      {/* Scrollable Grid Container for dishes */}
      <div className="flex-1 overflow-y-auto pr-1">
        <div className="grid grid-cols-3 sm:grid-cols-4 gap-2.5 pb-3">
          {!isReadOnly && (
            isCreatingDishLoading ? (
              <div className="aspect-square rounded-2xl bg-earth-beige/40 animate-pulse border border-earth-rust/20" />
            ) : (
              <button
                onClick={onOpenCreateDish}
                className="aspect-square rounded-2xl border-2 border-dashed border-earth-rust/30 hover:border-earth-rust text-earth-maroon/70 hover:text-earth-rust font-bold transition-all flex flex-col items-center justify-center gap-1.5 bg-white/70 shadow-xs hover:bg-white"
              >
                <div className="w-7 h-7 rounded-full bg-earth-rust/10 text-earth-rust flex items-center justify-center">
                  <PlusIcon className="w-4 h-4" />
                </div>
                <span className="text-[10px] tracking-tight">Add Dish</span>
              </button>
            )
          )}

          {filteredDishes.map((dish) => (
            <DraggableDishCard
              key={dish.id}
              dish={dish}
              isSelected={selectedDishIds.has(dish.id)}
              onToggle={onToggleDish}
              onEdit={isReadOnly ? undefined : onEditDish}
              onDelete={isReadOnly ? undefined : onDeleteDish}
              lastEatenDays={getDaysSinceLastEaten(
                spinHistory,
                dish.id,
                dish.name
              )}
              isBoosted={boostedDishIds.includes(dish.id)}
              onToggleBoost={onToggleBoost}
            />
          ))}
        </div>
      </div>
    </div>
  );
}
