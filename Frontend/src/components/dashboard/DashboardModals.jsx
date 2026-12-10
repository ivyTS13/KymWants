import DishModal from "../DishModal";
import CollectionModal from "../CollectionModal";
import DeleteConfirmModal from "../DeleteConfirmModal";
import WinnerModal from "../WinnerModal";
import RecentMealsModal from "./RecentMealsModal";

/**
 * Decoupled modal container for dashboard flows.
 * Receives grouped domain states instead of 17+ loose primitive props.
 */
export default function DashboardModals({
  dishModal,
  onCloseDishModal,
  selectedCollectionId,
  collectionModal,
  onCloseCollectionModal,
  deleteTarget,
  isDeleting,
  onCancelDelete,
  onConfirmDelete,
  winnerDish,
  onCloseWinnerModal,
  onAcceptWinner,
  onSpinAgain,
  canSpinAgain,
  isRecentMealsOpen,
  onCloseRecentMeals,
  spinHistory,
  onDeleteHistoryEntry,
}) {
  return (
    <>
      <DishModal
        isOpen={Boolean(dishModal?.isOpen)}
        onClose={onCloseDishModal}
        mode={dishModal?.mode || "create"}
        collectionId={selectedCollectionId}
        initialDish={dishModal?.dish}
      />

      <CollectionModal
        isOpen={Boolean(collectionModal?.isOpen)}
        onClose={onCloseCollectionModal}
        initialCollection={collectionModal?.collection}
      />

      <DeleteConfirmModal
        isOpen={Boolean(deleteTarget?.isOpen)}
        dishToDelete={deleteTarget?.type === "dish" ? deleteTarget.item : null}
        collectionToDelete={
          deleteTarget?.type === "collection" ? deleteTarget.item : null
        }
        isDeletingDishLoading={isDeleting}
        onCancel={onCancelDelete}
        onConfirm={onConfirmDelete}
      />

      <WinnerModal
        dish={winnerDish}
        onClose={onCloseWinnerModal}
        onAcceptWinner={onAcceptWinner}
        onSpinAgain={onSpinAgain}
        canSpinAgain={canSpinAgain}
      />

      <RecentMealsModal
        isOpen={Boolean(isRecentMealsOpen)}
        onClose={onCloseRecentMeals}
        history={spinHistory}
        onDeleteEntry={onDeleteHistoryEntry}
      />
    </>
  );
}
