export async function checkHealth(request: typeof fetch = fetch): Promise<boolean> {
  try {
    const response = await request('/api/health', {
      cache: 'no-store',
      signal: AbortSignal.timeout(5000)
    })
    return response.ok && (await response.json())?.status === 'ok'
  } catch {
    return false
  }
}
