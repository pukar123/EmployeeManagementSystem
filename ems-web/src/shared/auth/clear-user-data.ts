import type { QueryClient } from "@tanstack/react-query";

/**
 * B20 round 2 (review C4): forget every cached API answer when the signed-in user goes or changes, so the next person
 * in the same tab never sees the last one's data (for example the audit view's names and reasons) while their own
 * requests are on the way. Queries in flight are cancelled first. EMS keeps no persisted query cache, so the
 * in-memory cache is all there is to clear.
 */
export function clearCachedUserData(queryClient: Pick<QueryClient, "cancelQueries" | "clear">): void {
  void queryClient.cancelQueries();
  queryClient.clear();
}

/**
 * True when the cache must be cleared because the user changed: signed out, or a different user signed in. The first
 * reading (`previous` undefined) and the same user again are not changes.
 */
export function isUserChange(previous: number | null | undefined, current: number | null): boolean {
  return previous !== undefined && previous !== current;
}
