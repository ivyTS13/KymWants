import { useEffect, useId, useRef, useState } from "react";
import { CheckIcon } from "../icons/UiIcons";

export default function StyledSelect({
  id,
  ariaLabel,
  ariaLabelledBy,
  value,
  onChange,
  options = [],
  placeholder = "Select…",
  size = "md",
  className = "",
}) {
  const [isOpen, setIsOpen] = useState(false);
  const rootRef = useRef(null);
  const generatedId = useId();
  const listboxId = `${id || generatedId}-listbox`;

  const selectedOption = options.find((opt) => String(opt.value) === String(value));

  useEffect(() => {
    if (!isOpen) return;

    const handleClickOutside = (e) => {
      if (rootRef.current && !rootRef.current.contains(e.target)) {
        setIsOpen(false);
      }
    };
    const handleKeyDown = (e) => {
      if (e.key === "Escape") {
        setIsOpen(false);
      }
    };

    document.addEventListener("mousedown", handleClickOutside);
    document.addEventListener("keydown", handleKeyDown);
    return () => {
      document.removeEventListener("mousedown", handleClickOutside);
      document.removeEventListener("keydown", handleKeyDown);
    };
  }, [isOpen]);

  const handleSelect = (opt) => {
    if (opt.disabled) return;
    onChange?.(opt.value);
    setIsOpen(false);
  };

  const triggerClasses =
    size === "sm"
      ? "px-3 py-1 rounded-full text-[11px] font-semibold bg-earth-beige/55 hover:bg-earth-beige border border-earth-rust/20 text-earth-maroon gap-1.5"
      : "w-full px-3.5 py-2.5 rounded-xl text-xs font-medium bg-earth-beige/35 hover:bg-earth-beige/55 border border-earth-rust/25 text-earth-maroon justify-between gap-2";

  return (
    <div ref={rootRef} className={`relative ${size === "sm" ? "inline-block" : "w-full"} ${className}`}>
      <button
        id={id}
        type="button"
        role="combobox"
        aria-haspopup="listbox"
        aria-expanded={isOpen}
        aria-controls={listboxId}
        aria-label={ariaLabel}
        aria-labelledby={ariaLabelledBy}
        onClick={() => setIsOpen((prev) => !prev)}
        className={`flex items-center transition-all focus:outline-none focus:border-earth-rust focus:ring-2 focus:ring-earth-rust/20 ${triggerClasses}`}
      >
        <span className={`truncate ${selectedOption ? "text-earth-maroon" : "text-earth-maroon/50"}`}>
          {selectedOption ? selectedOption.label : placeholder}
        </span>
        <svg
          xmlns="http://www.w3.org/2000/svg"
          viewBox="0 0 20 20"
          fill="currentColor"
          aria-hidden="true"
          className={`w-3.5 h-3.5 text-earth-rust/80 shrink-0 transition-transform duration-150 ${
            isOpen ? "rotate-180" : ""
          }`}
        >
          <path
            fillRule="evenodd"
            d="M5.23 7.21a.75.75 0 011.06.02L10 11.168l3.71-3.938a.75.75 0 111.08 1.04l-4.25 4.5a.75.75 0 01-1.08 0l-4.25-4.5a.75.75 0 01.02-1.06z"
            clipRule="evenodd"
          />
        </svg>
      </button>

      {isOpen && (
        <ul
          id={listboxId}
          role="listbox"
          className={`absolute left-0 mt-1.5 z-50 bg-white rounded-2xl border border-earth-rust/20 shadow-xl py-1.5 max-h-56 overflow-y-auto ${
            size === "sm" ? "min-w-[140px]" : "w-full"
          }`}
        >
          {options.map((opt) => {
            const isSelected = String(opt.value) === String(value);
            return (
              <li key={String(opt.value)} role="option" aria-selected={isSelected}>
                <button
                  type="button"
                  disabled={opt.disabled}
                  onClick={() => handleSelect(opt)}
                  className={`w-full text-left px-3.5 py-2 text-xs flex items-center justify-between gap-2 transition-colors ${
                    opt.disabled
                      ? "text-earth-maroon/35 cursor-not-allowed"
                      : isSelected
                        ? "bg-earth-rust/10 text-earth-rust font-bold"
                        : "text-earth-maroon hover:bg-earth-beige/55 font-medium"
                  }`}
                >
                  <span className="truncate">{opt.label}</span>
                  {isSelected && <CheckIcon className="w-3.5 h-3.5 text-earth-rust shrink-0" />}
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}
