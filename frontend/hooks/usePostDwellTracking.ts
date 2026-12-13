import { useFocusEffect } from 'expo-router';
import { useCallback, useEffect, useRef } from 'react';
import { AppState, type ViewToken } from 'react-native';
import type { BE_PostViewEntry } from '../services/backendTypes';
import { recordPostViews } from '../services/postService';
import { createLogger } from '../utils/logger';

const logger = createLogger('usePostDwellTracking');

const MIN_DWELL_MS = 1_000;
const FLUSH_INTERVAL_MS = 15_000;
const FLUSH_BATCH_SIZE = 20;
const MAX_VIEWS_PER_REQUEST = 50;

const VIEWABILITY_CONFIG = { itemVisiblePercentThreshold: 50 };

/**
 * Measures how long each post stays at least half on screen in a FlatList and reports it
 * in batches to POST /post/views, which feeds the For You interest profile.
 */
export function usePostDwellTracking() {
  // postId -> time it became visible, or null while the screen is blurred or the app is backgrounded.
  const visibleSince = useRef(new Map<string, number | null>());
  const pending = useRef(new Map<string, number>());
  const isActive = useRef(true);

  const addDwell = useCallback((postId: string, dwellMs: number) => {
    if (dwellMs < MIN_DWELL_MS) return;
    pending.current.set(postId, (pending.current.get(postId) ?? 0) + dwellMs);
  }, []);

  const flush = useCallback(() => {
    if (pending.current.size === 0) return;
    const views: BE_PostViewEntry[] = Array.from(pending.current, ([postId, dwellMs]) => ({
      postId,
      dwellMs: Math.round(dwellMs),
    }));
    pending.current.clear();
    for (let i = 0; i < views.length; i += MAX_VIEWS_PER_REQUEST) {
      recordPostViews(views.slice(i, i + MAX_VIEWS_PER_REQUEST)).catch((error) =>
        logger.warn('Failed to record post views', error),
      );
    }
  }, []);

  const pause = useCallback(() => {
    if (!isActive.current) return;
    isActive.current = false;
    const now = Date.now();
    visibleSince.current.forEach((since, postId) => {
      if (since !== null) addDwell(postId, now - since);
      visibleSince.current.set(postId, null);
    });
    flush();
  }, [addDwell, flush]);

  const resume = useCallback(() => {
    if (isActive.current) return;
    isActive.current = true;
    const now = Date.now();
    visibleSince.current.forEach((_, postId) => visibleSince.current.set(postId, now));
  }, []);

  const onViewableItemsChanged = useRef(({ changed }: { changed: ViewToken[] }) => {
    const now = Date.now();
    for (const token of changed) {
      const postId = token.key;
      if (token.isViewable) {
        visibleSince.current.set(postId, isActive.current ? now : null);
      } else {
        const since = visibleSince.current.get(postId);
        if (since != null) addDwell(postId, now - since);
        visibleSince.current.delete(postId);
      }
    }
    if (pending.current.size >= FLUSH_BATCH_SIZE) flush();
  }).current;

  useFocusEffect(
    useCallback(() => {
      resume();
      return pause;
    }, [pause, resume]),
  );

  useEffect(() => {
    const subscription = AppState.addEventListener('change', (state) => {
      if (state === 'active') resume();
      else pause();
    });
    const interval = setInterval(flush, FLUSH_INTERVAL_MS);
    return () => {
      subscription.remove();
      clearInterval(interval);
      pause();
    };
  }, [flush, pause, resume]);

  return { onViewableItemsChanged, viewabilityConfig: VIEWABILITY_CONFIG };
}
