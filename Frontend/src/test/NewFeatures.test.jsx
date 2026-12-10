import { describe, it, expect, vi, beforeEach } from "vitest";
import { act, render, screen, fireEvent, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";

const { mockHubConnection } = vi.hoisted(() => ({
  mockHubConnection: {
    on: vi.fn(),
    onreconnecting: vi.fn(),
    onreconnected: vi.fn(),
    onclose: vi.fn(),
    start: vi.fn().mockResolvedValue(undefined),
    stop: vi.fn().mockResolvedValue(undefined),
    invoke: vi.fn(),
    state: "Connected",
  },
}));

vi.mock("@microsoft/signalr", () => ({
  HubConnectionState: { Disconnected: "Disconnected" },
  LogLevel: { Warning: 3 },
  HubConnectionBuilder: class {
    withUrl() { return this; }
    withAutomaticReconnect() { return this; }
    configureLogging() { return this; }
    build() { return mockHubConnection; }
  },
}));

vi.mock("../api/axios", () => ({
  registerUnauthorizedHandler: vi.fn(),
  default: {
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
    delete: vi.fn(),
  },
}));

import apiClient from "../api/axios";
import useCollectionStore from "../store/useCollectionStore";
import WinnerModal from "../components/WinnerModal";
import QuickListForm from "../components/dashboard/QuickListForm";
import DishGrid from "../components/dashboard/DishGrid";
import ChatDialog from "../components/chat/ChatDialog";
import SpinRoomPage from "../pages/SpinRoomPage";
import SharedCollectionsSidebar from "../components/dashboard/SharedCollectionsSidebar";

describe("New KymWants Features", () => {
  beforeEach(() => {
    vi.clearAllMocks();
    useCollectionStore.setState({
      myCollections: [],
      sharedCollections: [],
      wheelDishes: [],
      selectedCollection: null,
    });
  });

  it("WinnerModal shows Spin Again (Exclude) and Find Nearby Google Maps link", () => {
    const onSpinAgain = vi.fn();
    const onAcceptWinner = vi.fn();
    const dish = { id: "d1", name: "Pho Bo", categoryName: "Main Course" };

    render(
      <WinnerModal
        dish={dish}
        onClose={vi.fn()}
        onSpinAgain={onSpinAgain}
        onAcceptWinner={onAcceptWinner}
        canSpinAgain={true}
      />
    );

    const mapsLink = screen.getByRole("link", { name: /Find Nearby/i });
    expect(mapsLink).toHaveAttribute(
      "href",
      "https://www.google.com/maps/search/?api=1&query=Pho%20Bo"
    );

    fireEvent.click(screen.getByRole("button", { name: /Spin Again/i }));
    expect(onSpinAgain).toHaveBeenCalledWith(dish);

    fireEvent.click(screen.getByRole("button", { name: /Sounds Great/i }));
    expect(onAcceptWinner).toHaveBeenCalledWith(dish);
  });

  it("QuickListForm lets authenticated users save generated dishes as a collection", async () => {
    const onSaveAsCollection = vi.fn().mockResolvedValue({ success: true });
    const dishes = [{ id: "c1", name: "Matcha Waffle" }];

    render(
      <QuickListForm
        customText="Matcha Waffle"
        setCustomText={vi.fn()}
        onGenerate={vi.fn()}
        customDishes={dishes}
        selectedDishIds={new Set()}
        onToggleDish={vi.fn()}
        isAuthenticated={true}
        onSaveAsCollection={onSaveAsCollection}
      />
    );

    fireEvent.click(
      screen.getByRole("button", { name: /Save Quick List as Collection/i })
    );

    const nameInput = screen.getByLabelText(/Collection name/i);
    fireEvent.change(nameInput, { target: { value: "Brunch Ideas" } });
    fireEvent.click(screen.getByRole("button", { name: /^Save$/i }));

    await waitFor(() => {
      expect(onSaveAsCollection).toHaveBeenCalledWith("Brunch Ideas", dishes);
    });
  });

  it("DishGrid filters dishes by prep time and price tier", () => {
    const collection = {
      id: "col1",
      name: "Lunch",
      userName: "Chef",
      isShared: true,
      dishes: [
        {
          id: "1",
          name: "Quick Ramen",
          categoryName: "Main Course",
          prepMinutes: 10,
          priceTier: 1,
        },
        {
          id: "2",
          name: "Slow Braise",
          categoryName: "Main Course",
          prepMinutes: 90,
          priceTier: 3,
        },
      ],
    };

    render(
      <DishGrid
        selectedCollection={collection}
        onBack={vi.fn()}
        onSelectAll={vi.fn()}
        onClearAll={vi.fn()}
        isCreatingDishLoading={false}
        onOpenCreateDish={vi.fn()}
        selectedDishIds={new Set()}
        onToggleDish={vi.fn()}
      />
    );

    expect(screen.getByText("Quick Ramen")).toBeInTheDocument();
    expect(screen.getByText("Slow Braise")).toBeInTheDocument();

    fireEvent.click(screen.getByRole("combobox", { name: /Filter by prep time/i }));
    fireEvent.click(screen.getByRole("button", { name: /<= 15 min/i }));

    expect(screen.getByText("Quick Ramen")).toBeInTheDocument();
    expect(screen.queryByText("Slow Braise")).not.toBeInTheDocument();
  });

  it("SharedCollectionsSidebar lists shared collections and supports Save copy", () => {
    const onSelect = vi.fn();
    const onFork = vi.fn();
    const shared = [
      { id: "s1", name: "Street Eats", userName: "Kym", isShared: true, dishes: [{ id: "d1" }] },
    ];

    render(
      <SharedCollectionsSidebar
        isLoading={false}
        sharedCollections={shared}
        onSelectCollection={onSelect}
        onForkCollection={onFork}
        isAuthenticated={true}
      />
    );

    expect(screen.getByText("Street Eats")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: /Save copy/i }));
    expect(onFork).toHaveBeenCalledWith("s1");
  });

  it("ChatDialog Concierge mode loads recommended dishes onto wheel and Build Menu saves collection", async () => {
    const recDish = {
      id: "dish-99",
      name: "Hot Udon",
      categoryName: "Main Course",
    };
    apiClient.post
      .mockResolvedValueOnce({
        data: {
          answer: "Try Hot Udon!",
          recommendedDishIds: [recDish.id],
          recommendedDishes: [recDish],
          tokensUsed: 50,
        },
      })
      .mockResolvedValueOnce({
        data: {
          collectionName: "Rainy Comfort",
          dishes: [{ name: "Miso Ramen", categoryId: 1 }],
          tokensUsed: 70,
        },
      })
      .mockResolvedValueOnce({
        data: {
          id: "new-col",
          name: "Rainy Comfort",
          isShared: false,
          userName: "Me",
          dishes: [],
        },
      });

    render(<ChatDialog isOpen={true} onClose={vi.fn()} />);

    // 1. Meal Concierge mode
    fireEvent.click(screen.getByRole("button", { name: /Meal Concierge/i }));
    const input = screen.getByLabelText(/^Message$/i);
    fireEvent.change(input, { target: { value: "Something warm" } });
    fireEvent.click(screen.getByRole("button", { name: /Send message/i }));

    await waitFor(() => {
      expect(
        screen.getByRole("button", { name: /Load 1 Picks onto Wheel/i })
      ).toBeInTheDocument();
    });

    fireEvent.click(
      screen.getByRole("button", { name: /Load 1 Picks onto Wheel/i })
    );
    expect(useCollectionStore.getState().wheelDishes).toEqual([recDish]);

    // 2. Build Menu mode
    fireEvent.click(screen.getByRole("button", { name: /Build Menu/i }));
    fireEvent.change(input, { target: { value: "Rainy comfort food" } });
    fireEvent.click(screen.getByRole("button", { name: /Send message/i }));

    await waitFor(() => {
      expect(
        screen.getByRole("button", { name: /Save as Collection/i })
      ).toBeInTheDocument();
    });

    fireEvent.click(
      screen.getByRole("button", { name: /Save as Collection/i })
    );

    await waitFor(() => {
      expect(screen.getByText(/Saved to My Collections!/i)).toBeInTheDocument();
    });
  });

  it("SpinRoomPage validates room code + 6-digit passcode and enters waiting lobby until host approves", async () => {
    mockHubConnection.invoke.mockResolvedValueOnce({
      status: "PendingApproval",
      roomCode: "K7M9P2",
      requestId: "req-1",
    });

    render(
      <MemoryRouter>
        <SpinRoomPage />
      </MemoryRouter>
    );

    await waitFor(() => {
      expect(screen.getByText(/Live server connected/i)).toBeInTheDocument();
    });

    fireEvent.change(screen.getByLabelText(/Room code/i), {
      target: { value: "k7m9p2" },
    });
    fireEvent.change(screen.getByLabelText(/6-digit passcode/i), {
      target: { value: "482910" },
    });
    fireEvent.change(screen.getByLabelText(/Your display name/i), {
      target: { value: "Alice" },
    });
    fireEvent.click(
      screen.getByRole("button", { name: /Request seat at table/i })
    );

    await waitFor(() => {
      expect(mockHubConnection.invoke).toHaveBeenCalledWith(
        "RequestJoinRoom",
        "K7M9P2",
        "482910",
        "Alice"
      );
      expect(
        screen.getByText(/Waiting for host approval/i)
      ).toBeInTheDocument();
    });
  });

  it("SpinRoomPage renders ranked poll dishes without pass button and auto-dismisses alerts", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    try {
      mockHubConnection.invoke
        .mockRejectedValueOnce(new Error("Invalid room passcode."))
        .mockResolvedValueOnce({
          status: "Joined",
          roomCode: "K7M9P2",
          snapshot: {
            roomCode: "K7M9P2",
            collectionId: "c1",
            collectionName: "Dinner Poll",
            hostName: "Host",
            hostOnline: true,
            participants: [{ participantId: "p1", displayName: "Host", isHost: true, isOnline: true }],
            dishes: [
              { dishId: "d1", name: "Pho Bo", categoryName: "Main Course", profileImageUrl: null, votes: 2, votedBy: ["Host", "Alice"] },
              { dishId: "d2", name: "Tacos", categoryName: "Main Course", profileImageUrl: null, votes: 0, votedBy: [] },
            ],
            result: null,
            expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
          },
        });

      render(
        <MemoryRouter>
          <SpinRoomPage />
        </MemoryRouter>
      );

      await waitFor(() => {
        expect(screen.getByText(/Live server connected/i)).toBeInTheDocument();
      });

      fireEvent.change(screen.getByLabelText(/Room code/i), { target: { value: "K7M9P2" } });
      fireEvent.change(screen.getByLabelText(/6-digit passcode/i), { target: { value: "111111" } });
      fireEvent.change(screen.getByLabelText(/Your display name/i), { target: { value: "Alice" } });
      fireEvent.click(screen.getByRole("button", { name: /Request seat at table/i }));

      await waitFor(() => {
        expect(screen.getByRole("alert")).toHaveTextContent(/Invalid room passcode/i);
      });

      // Alert disappears automatically after 4.5s
      await act(async () => {
        await vi.advanceTimersByTimeAsync(4600);
      });
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();

      // Valid join enters ranked dish poll without Pass/Veto or Wheel
      fireEvent.click(screen.getByRole("button", { name: /Request seat at table/i }));
      await waitFor(() => {
        expect(screen.getByText("Dinner Poll")).toBeInTheDocument();
      });

      expect(screen.getByText("Pho Bo")).toBeInTheDocument();
      expect(screen.getByText("Leading")).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /^Pass$/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("region", { name: /Fortune wheel/i })).not.toBeInTheDocument();
    } finally {
      vi.useRealTimers();
    }
  });
});
