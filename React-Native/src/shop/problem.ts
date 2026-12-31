/**
 * What to tell a customer when a call fails: the reason Business Dash gave
 * when it turned the request down ("That coupon has expired"), else
 * [fallback]. Anything else an error says is for developers.
 */
export function problemText(error: unknown, fallback: string): string {
  if (!(error instanceof Error) || error.name !== 'BdApiError') return fallback
  const status = 'status' in error ? error.status : null
  return typeof status === 'number' && status >= 400 && status < 500 && error.message ? error.message : fallback
}
