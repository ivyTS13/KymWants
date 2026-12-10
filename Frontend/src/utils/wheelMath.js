export const SPIN_DURATION_MS = 5000;

export function computeWheelSegments(dishes = []) {
  if (!Array.isArray(dishes) || dishes.length === 0) return [];

  const weights = dishes.map((d) => {
    const w = Number(d?.weight);
    return Number.isFinite(w) && w > 0 ? w : 1;
  });
  const totalWeight = weights.reduce((sum, w) => sum + w, 0);

  let cursor = 0;
  return dishes.map((dish, index) => {
    const weight = weights[index];
    const span = (weight / totalWeight) * 360;
    const startDeg = cursor;
    const endDeg = index === dishes.length - 1 ? 360 : cursor + span;
    cursor = endDeg;

    return {
      dish,
      index,
      weight,
      startDeg,
      endDeg,
      midDeg: (startDeg + endDeg) / 2,
    };
  });
}

export function calculateWinnerIndex(newRotation, dishesOrCount) {
  if (typeof dishesOrCount === "number") {
    const numSlices = dishesOrCount;
    if (!numSlices) return 0;
    const sliceAngle = 360 / numSlices;
    const normalizedRotation = ((newRotation % 360) + 360) % 360;
    const winningAngle = (360 - normalizedRotation) % 360;
    return Math.min(numSlices - 1, Math.floor(winningAngle / sliceAngle));
  }

  const segments = computeWheelSegments(dishesOrCount);
  if (segments.length === 0) return 0;

  const normalizedRotation = ((newRotation % 360) + 360) % 360;
  const winningAngle = (360 - normalizedRotation) % 360;

  const match = segments.find(
    (seg) => winningAngle >= seg.startDeg && winningAngle < seg.endDeg
  );
  return match ? match.index : segments.length - 1;
}
