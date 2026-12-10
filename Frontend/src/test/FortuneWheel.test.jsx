import { describe, it, expect, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import FortuneWheel from '../components/FortuneWheel';
import {
  calculateWinnerIndex,
  computeWheelSegments,
  SPIN_DURATION_MS,
} from '../utils/wheelMath';

describe('FortuneWheel logic', () => {
  it('has consistent spin duration', () => {
    expect(SPIN_DURATION_MS).toBe(5000);
  });

  it('calculates correct winner index for 0 rotation', () => {
    expect(calculateWinnerIndex(0, 4)).toBe(0);
  });

  it('calculates correct index for rotation quarter turns', () => {
    // 4 slices: 90 deg each
    // When wheel rotates 90 deg clockwise, slice 3 moves under the top pointer
    expect(calculateWinnerIndex(90, 4)).toBe(3);
    expect(calculateWinnerIndex(180, 4)).toBe(2);
    expect(calculateWinnerIndex(270, 4)).toBe(1);
    expect(calculateWinnerIndex(360, 4)).toBe(0);
  });

  it('stays within valid slice index bounds across many random rotations', () => {
    const numSlices = 7;
    for (let r = 0; r <= 3600; r += 23) {
      const idx = calculateWinnerIndex(r, numSlices);
      expect(idx).toBeGreaterThanOrEqual(0);
      expect(idx).toBeLessThan(numSlices);
    }
  });

  it('handles edge case of 1 slice', () => {
    expect(calculateWinnerIndex(1234, 1)).toBe(0);
  });

  it('handles 0 slices safely', () => {
    expect(calculateWinnerIndex(100, 0)).toBe(0);
  });

  it('computes proportional segment degrees for weighted dishes', () => {
    const weighted = [
      { id: '1', name: 'Pho', weight: 2 },
      { id: '2', name: 'Boba', weight: 1 },
      { id: '3', name: 'Salad', weight: 1 },
    ];
    const segments = computeWheelSegments(weighted);
    expect(segments[0].startDeg).toBe(0);
    expect(segments[0].endDeg).toBe(180);
    expect(segments[1].startDeg).toBe(180);
    expect(segments[1].endDeg).toBe(270);
    expect(segments[2].startDeg).toBe(270);
    expect(segments[2].endDeg).toBe(360);

    // winningAngle = (360 - 200) = 160 -> belongs to segment 0 (0..180)
    expect(calculateWinnerIndex(200, weighted)).toBe(0);
    // winningAngle = (360 - 100) = 260 -> belongs to segment 1 (180..270)
    expect(calculateWinnerIndex(100, weighted)).toBe(1);
  });
});

describe('FortuneWheel component & adaptive display', () => {
  it('renders empty wheel view when no dishes are provided', () => {
    render(<FortuneWheel dishes={[]} onWinnerSelected={vi.fn()} />);
    expect(screen.getByText(/The wheel is currently empty/i)).toBeInTheDocument();
  });

  it('renders dish names directly when dishes <= 10 without Dish Guide', () => {
    const dishes = [
      { id: '1', name: 'Matcha Latte' },
      { id: '2', name: 'Tonkatsu Ramen' },
      { id: '3', name: 'Boba Tea' },
    ];

    render(<FortuneWheel dishes={dishes} onWinnerSelected={vi.fn()} />);

    expect(screen.getByText('Matcha Latte')).toBeInTheDocument();
    expect(screen.getByText('Tonkatsu Ramen')).toBeInTheDocument();
    expect(screen.getByText('Boba Tea')).toBeInTheDocument();
    expect(screen.queryByText(/Dish Guide/i)).not.toBeInTheDocument();
  });

  it('renders numbered slices and Dish Guide legend when dishes > 10', () => {
    const dishes = Array.from({ length: 12 }, (_, i) => ({
      id: `dish-${i + 1}`,
      name: `Dish Item ${i + 1}`,
    }));

    render(<FortuneWheel dishes={dishes} onWinnerSelected={vi.fn()} />);

    expect(screen.getByText('Dish Guide')).toBeInTheDocument();
    expect(screen.getByText(/12 dishes on wheel/i)).toBeInTheDocument();
    expect(screen.getByText('Dish Item 1')).toBeInTheDocument();
    expect(screen.getByText('Dish Item 12')).toBeInTheDocument();
  });
});
