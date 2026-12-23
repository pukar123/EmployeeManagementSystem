/** Anything with `get` (Next's `ReadonlyURLSearchParams`, `URLSearchParams`), so the parsers stay pure and testable. */
export type SearchParamsLike = { get(name: string): string | null };
