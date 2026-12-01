import { create } from "zustand";
import apiClient from "../api/axios";

const GUEST_HISTORY_KEY = "kymwants_guest_spin_history";
const MAX_GUEST_ENTRIES = 20;

const readGuestHistory = () => {
  try {
    const raw = localStorage.getItem(GUEST_HISTORY_KEY);
    if (!raw) return [];
    const parsed = JSON.parse(raw);
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
};

const writeGuestHistory = (entries) => {
  try {
    localStorage.setItem(
      GUEST_HISTORY_KEY,
      JSON.stringify(entries.slice(0, MAX_GUEST_ENTRIES))
    );
  } catch {
    // Ignore storage quota errors
  }
};

export function getDaysSinceLastEaten(history, dishId, dishName) {
  if (!Array.isArray(history) || history.length === 0) return null;
  const normalizedName = String(dishName || "").trim().toLowerCase();

  const match = history.find(
    (h) =>
      (dishId && h.dishId === dishId) ||
      (normalizedName &&
        String(h.dishName || "").trim().toLowerCase() === normalizedName)
  );
  if (!match?.acceptedAtUtc) return null;

  const diffMs = Date.now() - new Date(match.acceptedAtUtc).getTime();
  if (!Number.isFinite(diffMs) || diffMs < 0) return 0;
  return Math.floor(diffMs / (1000 * 60 * 60 * 24));
}

const useSpinHistoryStore = create((set, get) => ({
  history: [],
  isLoading: false,
  avoidRecentRepeats: true,
  boostedDishIds: [],

  setAvoidRecentRepeats: (value) => set({ avoidRecentRepeats: Boolean(value) }),

  toggleBoostDish: (dishId) =>
    set((state) => {
      const exists = state.boostedDishIds.includes(dishId);
      return {
        boostedDishIds: exists
          ? state.boostedDishIds.filter((id) => id !== dishId)
          : [...state.boostedDishIds, dishId],
      };
    }),

  fetchHistory: async (isAuthenticated) => {
    if (!isAuthenticated) {
      set({ history: readGuestHistory(), isLoading: false });
      return;
    }

    set({ isLoading: true });
    try {
      const response = await apiClient.get("/SpinHistory/me?limit=20");
      set({ history: response.data || [], isLoading: false });
    } catch {
      set({ isLoading: false });
    }
  },

  recordAcceptedSpin: async (dish, collectionId, isAuthenticated) => {
    if (!dish?.name) return;

    if (!isAuthenticated) {
      const guestEntry = {
        id: `guest-${Date.now()}`,
        dishId: dish.isCustom ? null : dish.id,
        collectionId: collectionId || null,
        dishName: dish.name,
        categoryName: dish.categoryName || null,
        acceptedAtUtc: new Date().toISOString(),
      };
      const next = [guestEntry, ...get().history].slice(0, MAX_GUEST_ENTRIES);
      writeGuestHistory(next);
      set({ history: next });
      return;
    }

    try {
      const response = await apiClient.post("/SpinHistory", {
        dishId: dish.isCustom ? null : dish.id,
        collectionId: collectionId || null,
        dishName: dish.name,
        categoryName: dish.categoryName || null,
      });
      set((state) => ({
        history: [response.data, ...state.history].slice(0, 30),
      }));
    } catch (error) {
      console.error("Failed to record spin history", error);
    }
  },

  deleteHistoryEntry: async (id, isAuthenticated) => {
    if (!isAuthenticated || String(id).startsWith("guest-")) {
      const next = get().history.filter((h) => h.id !== id);
      writeGuestHistory(next);
      set({ history: next });
      return;
    }

    try {
      await apiClient.delete(`/SpinHistory/${id}`);
      set((state) => ({
        history: state.history.filter((h) => h.id !== id),
      }));
    } catch (error) {
      console.error("Failed to delete spin history entry", error);
    }
  },
}));

export default useSpinHistoryStore;
