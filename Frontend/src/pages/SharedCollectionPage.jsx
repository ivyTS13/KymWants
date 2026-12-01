import { useEffect, useState } from "react";
import { useParams, useNavigate, Link } from "react-router-dom";
import apiClient from "../api/axios";
import useUserStore from "../store/useUserStore";
import useCollectionStore from "../store/useCollectionStore";
import Layout from "../components/KymLayout";
import FortuneWheel from "../components/FortuneWheel";
import WinnerModal from "../components/WinnerModal";
import { PATHS } from "../router/paths";

export default function SharedCollectionPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const isAuthenticated = useUserStore((state) => state.isAuthenticated);
  const forkSharedCollection = useCollectionStore(
    (state) => state.forkSharedCollection
  );

  const [collection, setCollection] = useState(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState("");
  const [winnerDish, setWinnerDish] = useState(null);
  const [forkStatus, setForkStatus] = useState("");

  useEffect(() => {
    let active = true;
    const loadShared = async () => {
      setIsLoading(true);
      setError("");
      try {
        const res = await apiClient.get(`/Collections/shared/${id}`);
        if (active) setCollection(res.data);
      } catch {
        if (active) {
          setError("This shared collection was not found or is no longer public.");
        }
      } finally {
        if (active) setIsLoading(false);
      }
    };
    loadShared();
    return () => {
      active = false;
    };
  }, [id]);

  useEffect(() => {
    if (!forkStatus) return;
    const timer = setTimeout(() => setForkStatus(""), 4500);
    return () => clearTimeout(timer);
  }, [forkStatus]);

  const handleFork = async () => {
    if (!isAuthenticated) {
      navigate(PATHS.LOGIN);
      return;
    }
    const result = await forkSharedCollection(id);
    if (result?.success) {
      setForkStatus("Saved a copy to your collections!");
    } else {
      setForkStatus(result?.error || "Failed to copy collection.");
    }
  };

  return (
    <Layout>
      <div className="max-w-4xl mx-auto py-6 px-4">
        {isLoading ? (
          <div className="bg-white/90 rounded-3xl p-10 text-center text-xs font-bold text-earth-maroon/70 border border-earth-rust/15">
            Loading shared collection...
          </div>
        ) : error ? (
          <div className="bg-white/90 rounded-3xl p-10 text-center border border-earth-rust/15">
            <p className="text-sm font-bold text-earth-maroon mb-3">{error}</p>
            <Link
              to={PATHS.DASHBOARD}
              className="inline-block bg-earth-rust text-white text-xs font-bold px-5 py-2.5 rounded-full"
            >
              Back to Studio
            </Link>
          </div>
        ) : (
          <div className="bg-white/90 backdrop-blur-md rounded-3xl p-6 sm:p-8 border border-earth-rust/20 shadow-xl">
            <div className="flex flex-wrap items-center justify-between gap-3 mb-6 pb-4 border-b border-earth-rust/15">
              <div>
                <span className="text-[10px] font-bold uppercase tracking-wider text-earth-rust bg-earth-rust/10 px-2.5 py-0.5 rounded-full">
                  Shared Collection
                </span>
                <h1 className="text-2xl font-extrabold text-earth-maroon mt-1 font-display">
                  {collection.name}
                </h1>
                <p className="text-xs text-earth-maroon/60">
                  Curated by {collection.userName} · {collection.dishes.length} dishes
                </p>
              </div>

              <button
                type="button"
                onClick={handleFork}
                className="bg-earth-rust hover:bg-earth-maroon text-white text-xs font-bold px-5 py-2.5 rounded-full transition-colors shadow-xs"
              >
                {isAuthenticated
                  ? "Save Copy to My Collections"
                  : "Log in to Save Copy"}
              </button>
            </div>

            {forkStatus && (
              <p className="mb-4 text-xs font-bold text-earth-rust bg-earth-rust/10 px-4 py-2 rounded-2xl">
                {forkStatus}
              </p>
            )}

            <div className="flex flex-col items-center">
              <FortuneWheel
                dishes={collection.dishes}
                onWinnerSelected={setWinnerDish}
              />
            </div>
          </div>
        )}
      </div>

      <WinnerModal dish={winnerDish} onClose={() => setWinnerDish(null)} />
    </Layout>
  );
}
