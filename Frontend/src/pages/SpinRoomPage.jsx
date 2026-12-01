import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate, useParams, useSearchParams } from "react-router-dom";
import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import useUserStore from "../store/useUserStore";
import useCollectionStore from "../store/useCollectionStore";
import { wakeServerDirect } from "../utils/serverWake";
import Layout from "../components/KymLayout";
import StyledSelect from "../components/ui/StyledSelect";
import WinnerModal from "../components/WinnerModal";
import { UtensilsIcon, SparklesIcon, BookMenuIcon, CheckIcon } from "../components/icons/UiIcons";
import { PATHS } from "../router/paths";

const HUB_URL = import.meta.env.VITE_API_URL
  ? `${import.meta.env.VITE_API_URL}/api/hubs/spin-room`
  : "https://localhost:7037/api/hubs/spin-room";

const CONNECT_RETRY_DELAYS_MS = [1500, 3000, 4500, 6000];

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

export default function SpinRoomPage() {
  const { code: routeCode } = useParams();
  const [searchParams] = useSearchParams();
  const navigate = useNavigate();

  const initialCollectionParam = searchParams.get("collectionId") || "";
  const initialPasscodeParam = searchParams.get("passcode") || "";

  const user = useUserStore((state) => state.user);
  const isAuthenticated = useUserStore((state) => state.isAuthenticated);
  const myCollections = useCollectionStore((state) => state.myCollections);
  const fetchMyCollections = useCollectionStore((state) => state.fetchMyCollections);

  const connectionRef = useRef(null);
  const [connectionState, setConnectionState] = useState("connecting");
  const [connectionHint, setConnectionHint] = useState("Connecting to live table server…");
  const [connectNonce, setConnectNonce] = useState(0);

  const [entryMode, setEntryMode] = useState(
    initialCollectionParam && !routeCode ? "host" : "join"
  );
  const [joinCode, setJoinCode] = useState((routeCode || "").toUpperCase());
  const [passcode, setPasscode] = useState(initialPasscodeParam.replace(/\D/g, "").slice(0, 6));
  const [displayName, setDisplayName] = useState(user?.displayName || "");
  const [selectedCollectionId, setSelectedCollectionId] = useState(initialCollectionParam);

  const [pendingState, setPendingState] = useState(null);
  const [roomSnapshot, setRoomSnapshot] = useState(null);
  const [pendingRequests, setPendingRequests] = useState([]);
  const [isHostLocal, setIsHostLocal] = useState(false);
  const [myVotedIds, setMyVotedIds] = useState(() => new Set());
  const [copiedInvite, setCopiedInvite] = useState(false);
  const [error, setError] = useState("");
  const [closedNotice, setClosedNotice] = useState("");
  const [winnerDish, setWinnerDish] = useState(null);
  const [isSubmitting, setIsSubmitting] = useState(false);

  useEffect(() => {
    if (isAuthenticated && myCollections.length === 0) {
      fetchMyCollections();
    }
  }, [isAuthenticated, myCollections.length, fetchMyCollections]);

  // Auto-dismiss transient alerts
  useEffect(() => {
    if (!error) return;
    const timer = setTimeout(() => setError(""), 4500);
    return () => clearTimeout(timer);
  }, [error]);

  useEffect(() => {
    if (!closedNotice) return;
    const timer = setTimeout(() => setClosedNotice(""), 5000);
    return () => clearTimeout(timer);
  }, [closedNotice]);

  const effectiveDisplayName = displayName || user?.displayName || "";

  useEffect(() => {
    let cancelled = false;
    const conn = new HubConnectionBuilder()
      .withUrl(HUB_URL, { withCredentials: true })
      .withAutomaticReconnect([0, 2000, 5000, 10000])
      .configureLogging(LogLevel.Warning)
      .build();

    conn.on("RoomStateUpdated", (snapshot) => {
      setRoomSnapshot((prev) => ({
        ...snapshot,
        passcode: snapshot.passcode ?? prev?.passcode ?? null,
        pendingRequests: snapshot.pendingRequests ?? prev?.pendingRequests ?? null,
      }));
      if (Array.isArray(snapshot.pendingRequests)) {
        setPendingRequests(snapshot.pendingRequests);
      }
    });

    conn.on("JoinRequestReceived", (req) => {
      setPendingRequests((prev) => {
        if (prev.some((r) => r.requestId === req.requestId)) return prev;
        return [...prev, req];
      });
    });

    conn.on("JoinApproved", (snapshot) => {
      setPendingState(null);
      setError("");
      setIsHostLocal(false);
      setRoomSnapshot(snapshot);
    });

    conn.on("JoinRejected", (reason) => {
      setPendingState(null);
      setError(reason || "The host declined your request to join.");
    });

    conn.on("PollFinished", (snapshot) => {
      setRoomSnapshot((prev) => ({
        ...snapshot,
        passcode: prev?.passcode ?? null,
        pendingRequests: prev?.pendingRequests ?? null,
      }));
      if (snapshot?.result) {
        setWinnerDish({
          id: snapshot.result.winningDishId,
          name: snapshot.result.winningDishName,
          categoryName: snapshot.result.winningCategoryName,
          profileImageUrl: snapshot.result.winningImageUrl,
        });
      }
    });

    conn.on("RoomClosed", (reason) => {
      setRoomSnapshot(null);
      setPendingState(null);
      setPendingRequests([]);
      setClosedNotice(reason || "This group poll has ended.");
    });

    conn.onreconnecting(() => {
      if (!cancelled) {
        setConnectionState("reconnecting");
        setConnectionHint("Reconnecting to table…");
      }
    });

    conn.onreconnected(() => {
      if (!cancelled) {
        setConnectionState("connected");
        setConnectionHint("");
      }
    });

    conn.onclose(() => {
      if (!cancelled) {
        setConnectionState("error");
        setConnectionHint("Disconnected from live group server.");
      }
    });

    const startWithRetry = async () => {
      setConnectionState("connecting");
      setError("");
      setConnectionHint("Connecting to live group server…");

      void wakeServerDirect();

      for (let attempt = 0; attempt <= CONNECT_RETRY_DELAYS_MS.length; attempt += 1) {
        if (cancelled) return;
        try {
          await conn.start();
          if (cancelled) {
            await conn.stop();
            return;
          }
          connectionRef.current = conn;
          setConnectionState("connected");
          setConnectionHint("");
          return;
        } catch {
          if (attempt === CONNECT_RETRY_DELAYS_MS.length) {
            if (!cancelled) {
              setConnectionState("error");
              setConnectionHint(
                "Unable to reach the live group server. Check that the backend is running or try reconnecting."
              );
            }
            return;
          }
          if (!cancelled) {
            setConnectionHint(
              `Waking live group server (attempt ${attempt + 2}/${CONNECT_RETRY_DELAYS_MS.length + 1})…`
            );
          }
          await Promise.all([wakeServerDirect(), sleep(CONNECT_RETRY_DELAYS_MS[attempt])]);
        }
      }
    };

    void startWithRetry();

    return () => {
      cancelled = true;
      connectionRef.current = null;
      if (conn.state !== HubConnectionState.Disconnected) {
        void conn.stop();
      }
    };
  }, [connectNonce]);

  const handleRetryConnect = () => {
    setConnectNonce((n) => n + 1);
  };

  const handleCreateRoom = async (e) => {
    e.preventDefault();
    if (!connectionRef.current || !selectedCollectionId || isSubmitting) return;
    setError("");
    setClosedNotice("");
    setIsSubmitting(true);
    try {
      const snapshot = await connectionRef.current.invoke(
        "CreateRoom",
        selectedCollectionId,
        effectiveDisplayName || "Host"
      );
      setIsHostLocal(true);
      setRoomSnapshot(snapshot);
      setPendingRequests(snapshot.pendingRequests || []);
      setMyVotedIds(new Set());
      navigate(`${PATHS.ROOM}/${snapshot.roomCode}`, { replace: true });
    } catch (err) {
      setError(err?.message || "Failed to open live room.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleRequestJoin = async (e) => {
    e.preventDefault();
    if (!connectionRef.current || isSubmitting) return;
    const cleanCode = joinCode.trim().toUpperCase();
    const cleanPass = passcode.replace(/\D/g, "");
    if (cleanCode.length !== 6) {
      setError("Enter the 6-character room code.");
      return;
    }
    if (cleanPass.length !== 6) {
      setError("Enter the 6-digit passcode.");
      return;
    }

    setError("");
    setClosedNotice("");
    setIsSubmitting(true);
    try {
      const res = await connectionRef.current.invoke(
        "RequestJoinRoom",
        cleanCode,
        cleanPass,
        effectiveDisplayName.trim() || "Guest"
      );

      if (res.status === "Joined" && res.snapshot) {
        setRoomSnapshot(res.snapshot);
        setIsHostLocal(Boolean(user?.displayName && res.snapshot.hostName === user.displayName));
        if (Array.isArray(res.snapshot.pendingRequests)) {
          setPendingRequests(res.snapshot.pendingRequests);
        }
        navigate(`${PATHS.ROOM}/${res.roomCode}`, { replace: true });
      } else {
        setPendingState({
          roomCode: res.roomCode,
          requestId: res.requestId,
          displayName: effectiveDisplayName.trim() || "Guest",
        });
      }
    } catch (err) {
      setError(err?.message || "Could not join room. Check the code and passcode.");
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleDecision = async (requestId, approve) => {
    if (!connectionRef.current || !roomSnapshot) return;
    setError("");
    try {
      const hostSnapshot = await connectionRef.current.invoke(
        "RespondToJoinRequest",
        roomSnapshot.roomCode,
        requestId,
        approve
      );
      setRoomSnapshot(hostSnapshot);
      setPendingRequests(hostSnapshot.pendingRequests || []);
    } catch (err) {
      setError(err?.message || "Could not process guest request.");
    }
  };

  const handleToggleVote = async (dishId) => {
    if (!connectionRef.current || !roomSnapshot) return;
    setError("");
    try {
      await connectionRef.current.invoke(
        "ToggleVote",
        roomSnapshot.roomCode,
        dishId
      );
      setMyVotedIds((prev) => {
        const next = new Set(prev);
        if (next.has(dishId)) next.delete(dishId);
        else next.add(dishId);
        return next;
      });
    } catch (err) {
      setError(err?.message || "Failed to update vote.");
    }
  };

  const handleFinishPoll = async () => {
    if (!connectionRef.current || !roomSnapshot) return;
    setError("");
    try {
      await connectionRef.current.invoke("FinishPoll", roomSnapshot.roomCode);
    } catch (err) {
      setError(err?.message || "Only the host can finish the poll.");
    }
  };

  const handleCloseRoom = async () => {
    if (!connectionRef.current || !roomSnapshot) return;
    try {
      await connectionRef.current.invoke("CloseRoom", roomSnapshot.roomCode);
      setRoomSnapshot(null);
      setPendingRequests([]);
      setIsHostLocal(false);
      navigate(PATHS.ROOM, { replace: true });
    } catch (err) {
      setError(err?.message || "Could not close room.");
    }
  };

  const handleCopyInvite = async () => {
    if (!roomSnapshot?.roomCode || !roomSnapshot?.passcode) return;
    const inviteUrl = `${window.location.origin}${PATHS.ROOM}/${roomSnapshot.roomCode}?passcode=${roomSnapshot.passcode}`;
    try {
      await navigator.clipboard.writeText(inviteUrl);
      setCopiedInvite(true);
      setTimeout(() => setCopiedInvite(false), 2200);
    } catch {
      // Clipboard blocked
    }
  };

  const maxVotesInRoom = useMemo(() => {
    if (!roomSnapshot?.dishes?.length) return 0;
    return Math.max(...roomSnapshot.dishes.map((d) => d.votes || 0));
  }, [roomSnapshot?.dishes]);

  const totalVotesCast = useMemo(() => {
    if (!roomSnapshot?.dishes?.length) return 0;
    return roomSnapshot.dishes.reduce((sum, d) => sum + (d.votes || 0), 0);
  }, [roomSnapshot?.dishes]);

  const collectionOptions = useMemo(() => {
    return myCollections.map((c) => ({
      value: c.id,
      label: `${c.name} (${c.dishes?.length || 0} dishes)`,
      disabled: !c.dishes?.length,
    }));
  }, [myCollections]);

  const statusTone =
    connectionState === "connected"
      ? "bg-earth-green/12 text-earth-green border-earth-green/25"
      : connectionState === "error"
        ? "bg-red-50 text-red-700 border-red-200"
        : "bg-amber-50 text-amber-800 border-amber-200";

  return (
    <Layout>
      <div className="max-w-4xl mx-auto py-4 px-2 sm:px-4 space-y-4">
        {/* Connection Status Bar */}
        <div className="flex flex-wrap items-center justify-between gap-2">
          <button
            type="button"
            onClick={() => navigate(PATHS.DASHBOARD)}
            className="text-xs font-bold text-earth-maroon/75 hover:text-earth-rust transition-colors"
          >
            &larr; Back to studio
          </button>

          <div className="flex items-center gap-2">
            <span
              role="status"
              className={`inline-flex items-center gap-1.5 text-[11px] font-semibold px-3 py-1 rounded-full border ${statusTone}`}
            >
              <span
                className={`w-1.5 h-1.5 rounded-full ${
                  connectionState === "connected"
                    ? "bg-earth-green"
                    : connectionState === "error"
                      ? "bg-red-500"
                      : "bg-amber-500 animate-pulse"
                }`}
              />
              {connectionState === "connected"
                ? "Live server connected"
                : connectionHint || "Connecting…"}
            </span>

            {connectionState === "error" && (
              <button
                type="button"
                onClick={handleRetryConnect}
                className="text-[11px] font-bold px-3 py-1 rounded-full bg-earth-rust text-white hover:bg-earth-maroon transition-colors"
              >
                Reconnect
              </button>
            )}
          </div>
        </div>

        {closedNotice && (
          <div className="bg-white border border-earth-rust/25 text-earth-maroon px-4 py-3 rounded-2xl text-xs font-semibold flex items-center justify-between gap-3 shadow-xs">
            <span>{closedNotice}</span>
            <button
              type="button"
              onClick={() => setClosedNotice("")}
              aria-label="Dismiss notice"
              className="text-earth-rust font-bold"
            >
              ×
            </button>
          </div>
        )}

        {error && (
          <div
            role="alert"
            className="bg-red-50 border border-red-200 text-red-700 px-4 py-3 rounded-2xl text-xs font-semibold flex items-center justify-between gap-3"
          >
            <span>{error}</span>
            <button
              type="button"
              onClick={() => setError("")}
              aria-label="Dismiss alert"
              className="text-red-500 hover:text-red-800 font-bold"
            >
              ×
            </button>
          </div>
        )}

        {/* State 1: Waiting for Host Approval */}
        {pendingState && !roomSnapshot && (
          <div className="max-w-md mx-auto bg-white rounded-3xl border border-earth-rust/20 shadow-lg p-8 text-center space-y-4">
            <div className="w-14 h-14 mx-auto rounded-2xl bg-earth-rust/10 text-earth-rust flex items-center justify-center border border-earth-rust/20">
              <SparklesIcon className="w-6 h-6 motion-safe:animate-pulse" />
            </div>
            <h1 className="font-display text-2xl font-bold text-earth-maroon">
              Waiting for host approval
            </h1>
            <p className="text-xs text-earth-maroon/70 leading-relaxed">
              You asked to join room{" "}
              <span className="font-bold text-earth-maroon tabular-nums">
                {pendingState.roomCode}
              </span>{" "}
              as <span className="font-bold">{pendingState.displayName}</span>.
              The dish poll will open automatically once the host admits you.
            </p>
            <button
              type="button"
              onClick={() => setPendingState(null)}
              className="text-xs font-bold text-earth-maroon/70 hover:text-earth-maroon underline"
            >
              Cancel request
            </button>
          </div>
        )}

        {/* State 2: Focused Entry Lobby */}
        {!roomSnapshot && !pendingState && (
          <div className="max-w-lg mx-auto bg-white rounded-3xl border border-earth-rust/20 shadow-xl overflow-visible">
            <div className="px-6 pt-6 pb-5 bg-earth-beige/45 border-b border-earth-rust/15 rounded-t-3xl">
              <div className="flex items-center gap-2.5 mb-2">
                <div className="w-9 h-9 rounded-xl bg-earth-rust/10 text-earth-rust flex items-center justify-center border border-earth-rust/20">
                  <UtensilsIcon className="w-4 h-4" />
                </div>
                <div>
                  <h1 className="font-display text-2xl font-bold text-earth-maroon leading-tight">
                    Group Meal Poll
                  </h1>
                  <p className="text-xs text-earth-maroon/65">
                    Vote on dishes together and let the top pick win.
                  </p>
                </div>
              </div>

              <div
                role="tablist"
                aria-label="Room mode"
                className="grid grid-cols-2 gap-1 p-1 mt-4 bg-white rounded-2xl border border-earth-rust/15"
              >
                <button
                  role="tab"
                  type="button"
                  aria-selected={entryMode === "join"}
                  onClick={() => setEntryMode("join")}
                  className={`py-2 text-xs font-bold rounded-xl transition-colors ${
                    entryMode === "join"
                      ? "bg-earth-rust text-white shadow-xs"
                      : "text-earth-maroon/70 hover:text-earth-maroon"
                  }`}
                >
                  Join a Room
                </button>
                <button
                  role="tab"
                  type="button"
                  aria-selected={entryMode === "host"}
                  onClick={() => setEntryMode("host")}
                  className={`py-2 text-xs font-bold rounded-xl transition-colors ${
                    entryMode === "host"
                      ? "bg-earth-rust text-white shadow-xs"
                      : "text-earth-maroon/70 hover:text-earth-maroon"
                  }`}
                >
                  Host a Room
                </button>
              </div>
            </div>

            {entryMode === "join" ? (
              <form onSubmit={handleRequestJoin} className="p-6 space-y-4">
                <div className="grid grid-cols-2 gap-3">
                  <div>
                    <label
                      htmlFor="room-code-input"
                      className="block text-xs font-bold text-earth-maroon mb-1.5"
                    >
                      Room code
                    </label>
                    <input
                      id="room-code-input"
                      type="text"
                      maxLength={6}
                      value={joinCode}
                      onChange={(e) =>
                        setJoinCode(
                          e.target.value.toUpperCase().replace(/[^A-Z0-9]/g, "")
                        )
                      }
                      placeholder="K7M9P2"
                      className="w-full uppercase tracking-[0.2em] tabular-nums bg-earth-beige/35 border border-earth-rust/25 rounded-xl px-3.5 py-2.5 text-sm font-bold text-earth-maroon focus:outline-none focus:border-earth-rust focus:ring-2 focus:ring-earth-rust/20"
                      required
                    />
                  </div>

                  <div>
                    <label
                      htmlFor="room-passcode-input"
                      className="block text-xs font-bold text-earth-maroon mb-1.5"
                    >
                      6-digit passcode
                    </label>
                    <input
                      id="room-passcode-input"
                      type="text"
                      inputMode="numeric"
                      pattern="\d{6}"
                      maxLength={6}
                      value={passcode}
                      onChange={(e) =>
                        setPasscode(e.target.value.replace(/\D/g, "").slice(0, 6))
                      }
                      placeholder="482910"
                      className="w-full tracking-[0.2em] tabular-nums bg-earth-beige/35 border border-earth-rust/25 rounded-xl px-3.5 py-2.5 text-sm font-bold text-earth-maroon focus:outline-none focus:border-earth-rust focus:ring-2 focus:ring-earth-rust/20"
                      required
                    />
                  </div>
                </div>

                <div>
                  <label
                    htmlFor="guest-name-input"
                    className="block text-xs font-bold text-earth-maroon mb-1.5"
                  >
                    Your display name
                  </label>
                  <input
                    id="guest-name-input"
                    type="text"
                    maxLength={30}
                    value={effectiveDisplayName}
                    onChange={(e) => setDisplayName(e.target.value)}
                    placeholder="Alex"
                    className="w-full bg-earth-beige/35 border border-earth-rust/25 rounded-xl px-3.5 py-2.5 text-xs text-earth-maroon focus:outline-none focus:border-earth-rust focus:ring-2 focus:ring-earth-rust/20"
                    required
                  />
                </div>

                <button
                  type="submit"
                  disabled={connectionState !== "connected" || isSubmitting}
                  className="w-full bg-earth-rust hover:bg-earth-maroon text-white text-xs font-bold py-3 rounded-full transition-colors disabled:opacity-50 shadow-sm"
                >
                  {isSubmitting
                    ? "Sending request…"
                    : connectionState === "connected"
                      ? "Request seat at table"
                      : "Waiting for connection…"}
                </button>
              </form>
            ) : (
              <div className="p-6">
                {isAuthenticated ? (
                  <form onSubmit={handleCreateRoom} className="space-y-4">
                    <div>
                      <span
                        id="host-collection-label"
                        className="block text-xs font-bold text-earth-maroon mb-1.5"
                      >
                        Choose menu collection
                      </span>
                      <StyledSelect
                        id="host-collection-select"
                        ariaLabelledBy="host-collection-label"
                        value={selectedCollectionId}
                        onChange={setSelectedCollectionId}
                        options={collectionOptions}
                        placeholder="Select a collection…"
                      />
                    </div>

                    <div>
                      <label
                        htmlFor="host-name-input"
                        className="block text-xs font-bold text-earth-maroon mb-1.5"
                      >
                        Host display name
                      </label>
                      <input
                        id="host-name-input"
                        type="text"
                        maxLength={30}
                        value={effectiveDisplayName}
                        onChange={(e) => setDisplayName(e.target.value)}
                        placeholder="Host"
                        className="w-full bg-earth-beige/35 border border-earth-rust/25 rounded-xl px-3.5 py-2.5 text-xs text-earth-maroon focus:outline-none focus:border-earth-rust"
                      />
                    </div>

                    <p className="text-[11px] text-earth-maroon/65 leading-relaxed">
                      Creates a 6-character room code + 6-digit passcode. You
                      approve every guest before they can see or vote on dishes.
                    </p>

                    <button
                      type="submit"
                      disabled={
                        connectionState !== "connected" ||
                        !selectedCollectionId ||
                        isSubmitting
                      }
                      className="w-full bg-earth-maroon hover:bg-earth-rust text-white text-xs font-bold py-3 rounded-full transition-colors disabled:opacity-50 shadow-sm"
                    >
                      {isSubmitting ? "Opening room…" : "Open live poll room"}
                    </button>
                  </form>
                ) : (
                  <div className="text-center py-4 space-y-3">
                    <div className="w-10 h-10 mx-auto rounded-xl bg-earth-rust/10 text-earth-rust flex items-center justify-center">
                      <BookMenuIcon className="w-4 h-4" />
                    </div>
                    <p className="text-xs text-earth-maroon/75">
                      Sign in to host a live poll with one of your saved
                      collections.
                    </p>
                    <button
                      type="button"
                      onClick={() => navigate(PATHS.LOGIN)}
                      className="px-6 py-2.5 bg-earth-rust text-white text-xs font-bold rounded-full hover:bg-earth-maroon transition-colors"
                    >
                      Sign in to host
                    </button>
                  </div>
                )}
              </div>
            )}
          </div>
        )}

        {/* State 3: Active Ranked Dish Poll */}
        {roomSnapshot && (
          <div className="bg-white rounded-3xl border border-earth-rust/20 shadow-xl overflow-hidden">
            {/* Table Header */}
            <div className="px-5 py-4 bg-earth-beige/45 border-b border-earth-rust/15 flex flex-wrap items-center justify-between gap-3">
              <div>
                <h1 className="font-display text-xl sm:text-2xl font-bold text-earth-maroon leading-tight">
                  {roomSnapshot.collectionName}
                </h1>
                <div className="flex flex-wrap items-center gap-2 mt-1">
                  <span className="text-xs font-bold text-earth-maroon tabular-nums bg-white px-2.5 py-0.5 rounded-full border border-earth-rust/20">
                    Code: {roomSnapshot.roomCode}
                  </span>
                  {isHostLocal && roomSnapshot.passcode && (
                    <span className="text-xs font-bold text-earth-rust tabular-nums bg-white px-2.5 py-0.5 rounded-full border border-earth-rust/20">
                      Passcode: {roomSnapshot.passcode}
                    </span>
                  )}
                  <span className="text-[11px] text-earth-maroon/65">
                    {roomSnapshot.participants.length} voting · {totalVotesCast} total votes
                  </span>
                </div>
              </div>

              <div className="flex flex-wrap items-center gap-2">
                {isHostLocal && roomSnapshot.passcode && (
                  <button
                    type="button"
                    onClick={handleCopyInvite}
                    className="px-3.5 py-1.5 rounded-full text-xs font-bold bg-white border border-earth-rust/25 text-earth-maroon hover:text-earth-rust transition-colors shadow-xs"
                  >
                    {copiedInvite ? "Invite link copied" : "Copy invite link"}
                  </button>
                )}
                {isHostLocal && (
                  <button
                    type="button"
                    onClick={handleFinishPoll}
                    className="px-4 py-1.5 rounded-full text-xs font-bold bg-earth-rust hover:bg-earth-maroon text-white transition-colors shadow-xs"
                  >
                    Pick most voted
                  </button>
                )}
                {isHostLocal && (
                  <button
                    type="button"
                    onClick={handleCloseRoom}
                    className="px-3.5 py-1.5 rounded-full text-xs font-bold bg-red-50 text-red-700 hover:bg-red-100 border border-red-200 transition-colors"
                  >
                    End room
                  </button>
                )}
              </div>
            </div>

            {/* Guest Presence Bar */}
            <div className="px-5 py-2.5 border-b border-earth-rust/10 bg-white flex flex-wrap items-center gap-1.5">
              {roomSnapshot.participants.map((p) => (
                <span
                  key={p.participantId}
                  className={`inline-flex items-center gap-1.5 text-[11px] font-semibold px-2.5 py-1 rounded-full border ${
                    p.isHost
                      ? "bg-earth-rust/10 text-earth-rust border-earth-rust/25"
                      : "bg-earth-beige/50 text-earth-maroon border-earth-rust/10"
                  }`}
                >
                  <span
                    className={`w-1.5 h-1.5 rounded-full ${
                      p.isOnline ? "bg-earth-green" : "bg-earth-maroon/30"
                    }`}
                  />
                  {p.displayName}
                  {p.isHost ? " (Host)" : ""}
                </span>
              ))}
            </div>

            <div className="p-5 sm:p-6 space-y-4">
              {/* Winner Result Banner when Host finalizes poll */}
              {roomSnapshot.result && (
                <div className="rounded-2xl bg-earth-green/10 border border-earth-green/30 p-4 flex flex-wrap items-center justify-between gap-3">
                  <div className="flex items-center gap-3">
                    <div className="w-10 h-10 rounded-xl bg-earth-green text-white flex items-center justify-center shrink-0">
                      <SparklesIcon className="w-5 h-5" />
                    </div>
                    <div>
                      <p className="text-[11px] font-bold text-earth-green">
                        {roomSnapshot.result.wasTieBreaker
                          ? "Tie-breaker winner"
                          : "Most-voted winner"}{" "}
                        ({roomSnapshot.result.voteCount}{" "}
                        {roomSnapshot.result.voteCount === 1 ? "vote" : "votes"})
                      </p>
                      <h2 className="font-display text-xl font-bold text-earth-maroon">
                        {roomSnapshot.result.winningDishName}
                      </h2>
                    </div>
                  </div>
                  <a
                    href={`https://www.google.com/maps/search/?api=1&query=${encodeURIComponent(
                      roomSnapshot.result.winningDishName
                    )}`}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="px-4 py-2 rounded-full text-xs font-bold bg-white text-earth-maroon border border-earth-green/30 hover:bg-earth-beige/60 transition-colors"
                  >
                    Find nearby
                  </a>
                </div>
              )}

              {/* Host Doorbell Queue */}
              {isHostLocal && pendingRequests.length > 0 && (
                <div className="rounded-2xl border border-earth-rust/35 bg-earth-rust/5 p-3.5 space-y-2.5">
                  <p className="text-xs font-bold text-earth-rust">
                    Waiting to join ({pendingRequests.length})
                  </p>
                  <div className="grid sm:grid-cols-2 gap-2">
                    {pendingRequests.map((req) => (
                      <div
                        key={req.requestId}
                        className="flex items-center justify-between gap-2 bg-white rounded-xl px-3 py-2 border border-earth-rust/15"
                      >
                        <span className="text-xs font-bold text-earth-maroon truncate">
                          {req.displayName}
                        </span>
                        <div className="flex gap-1.5 shrink-0">
                          <button
                            type="button"
                            onClick={() => handleDecision(req.requestId, true)}
                            className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-earth-green text-white hover:opacity-90"
                          >
                            Admit
                          </button>
                          <button
                            type="button"
                            onClick={() => handleDecision(req.requestId, false)}
                            className="px-2.5 py-1 rounded-full text-[11px] font-bold bg-earth-beige text-earth-maroon hover:bg-red-50 hover:text-red-700"
                          >
                            Decline
                          </button>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}

              {/* Ranked Dish Leaderboard */}
              <div className="grid sm:grid-cols-2 gap-3">
                {roomSnapshot.dishes.map((dish) => {
                  const hasVoted = myVotedIds.has(dish.dishId);
                  const isLeading =
                    maxVotesInRoom > 0 && dish.votes === maxVotesInRoom;
                  const votePercent =
                    roomSnapshot.participants.length > 0
                      ? Math.min(
                          100,
                          Math.round(
                            (dish.votes / roomSnapshot.participants.length) * 100
                          )
                        )
                      : 0;

                  return (
                    <div
                      key={dish.dishId}
                      className={`relative rounded-2xl p-3.5 border transition-all flex flex-col gap-2.5 ${
                        isLeading
                          ? "bg-earth-rust/5 border-earth-rust/40 shadow-sm"
                          : "bg-earth-beige/25 border-earth-rust/15"
                      }`}
                    >
                      <div className="flex items-center justify-between gap-3">
                        <div className="flex items-center gap-3 min-w-0">
                          {dish.profileImageUrl ? (
                            <img
                              src={dish.profileImageUrl}
                              alt={dish.name}
                              className="w-11 h-11 rounded-xl object-cover shrink-0 border border-earth-rust/15"
                            />
                          ) : (
                            <div className="w-11 h-11 rounded-xl bg-white text-earth-rust flex items-center justify-center shrink-0 border border-earth-rust/15">
                              <UtensilsIcon className="w-4 h-4" />
                            </div>
                          )}
                          <div className="min-w-0">
                            <div className="flex items-center gap-1.5">
                              <p className="text-sm font-bold text-earth-maroon truncate">
                                {dish.name}
                              </p>
                              {isLeading && (
                                <span className="text-[10px] font-bold px-2 py-0.5 rounded-full bg-earth-rust text-white shrink-0">
                                  Leading
                                </span>
                              )}
                            </div>
                            <p className="text-[11px] text-earth-maroon/60 truncate">
                              {dish.categoryName || "Dish"} · {dish.votes}{" "}
                              {dish.votes === 1 ? "vote" : "votes"}
                            </p>
                          </div>
                        </div>

                        <button
                          type="button"
                          aria-pressed={hasVoted}
                          onClick={() => handleToggleVote(dish.dishId)}
                          className={`inline-flex items-center gap-1 px-3.5 py-1.5 rounded-full text-xs font-bold border transition-colors shrink-0 ${
                            hasVoted
                              ? "bg-earth-green text-white border-earth-green shadow-xs"
                              : "bg-white text-earth-maroon border-earth-rust/25 hover:border-earth-rust hover:text-earth-rust"
                          }`}
                        >
                          {hasVoted && <CheckIcon className="w-3.5 h-3.5" />}
                          <span>{hasVoted ? "Voted" : "Vote"}</span>
                        </button>
                      </div>

                      {/* Vote progress bar */}
                      <div className="h-1.5 w-full rounded-full bg-white/80 overflow-hidden border border-earth-rust/10">
                        <div
                          className={`h-full rounded-full transition-all duration-300 ${
                            isLeading ? "bg-earth-rust" : "bg-earth-green"
                          }`}
                          style={{ width: `${votePercent}%` }}
                        />
                      </div>

                      {dish.votedBy?.length > 0 && (
                        <p className="text-[10px] text-earth-maroon/65 truncate">
                          Picked by: {dish.votedBy.join(", ")}
                        </p>
                      )}
                    </div>
                  );
                })}
              </div>

              {!isHostLocal && !roomSnapshot.result && (
                <p className="text-center text-xs font-medium text-earth-maroon/65 pt-1">
                  Tap Vote on any dishes you want. {roomSnapshot.hostName} will
                  pick the most-voted winner when everyone is ready.
                </p>
              )}
            </div>
          </div>
        )}
      </div>

      <WinnerModal dish={winnerDish} onClose={() => setWinnerDish(null)} />
    </Layout>
  );
}
