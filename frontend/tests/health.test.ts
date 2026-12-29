import { describe, expect, it, vi } from 'vitest'
import { checkHealth } from '../src/lib/api/health'

describe('API availability', () => {
  it('accepts a healthy response from the same origin', async () => {
    const request = vi.fn<typeof fetch>().mockResolvedValue(Response.json({ status: 'ok' }))
    expect(await checkHealth(request)).toBe(true)
    expect(request).toHaveBeenCalledWith('/api/health', expect.objectContaining({ cache: 'no-store' }))
  })

  it('rejects an error status even with a healthy payload', async () => {
    expect(await checkHealth(async () => Response.json({ status: 'ok' }, { status: 503 }))).toBe(false)
  })

  it('handles a missing connection', async () => {
    expect(await checkHealth(async () => { throw new Error('offline') })).toBe(false)
  })

  it('rejects a static HTML fallback', async () => {
    expect(await checkHealth(async () => new Response('<html></html>'))).toBe(false)
  })
})
