/** True when the API answered with this HTTP status (axios error shape). */
export function isHttpStatus(error: unknown, status: number): boolean {
  return (error as { response?: { status?: number } } | null)?.response?.status === status;
}
