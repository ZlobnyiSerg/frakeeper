import { describe, expect, it, vi } from 'vitest'
import { ApiError, Client, pageUrl } from '../src/lib/api/client'
import { failure } from '../src/lib/format'

describe('same-origin owner API', () => {
  it('rotates CSRF on login, protects every mutation including logout, and fetches without caching', async () => {
    const transport = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(Response.json({ authenticated: false, csrfToken: 'guest' }))
      .mockResolvedValueOnce(Response.json({ authenticated: true, csrfToken: 'owner' }))
      .mockResolvedValueOnce(Response.json({ id: 8 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
    const client = new Client(vi.fn(), transport)
    await client.session()
    await client.session('test-password')
    await client.decide(8, { stars: 4, version: 2 })
    await client.split(10)
    await client.logout()
    const requests = transport.mock.calls
    expect(requests.map(([url, opts]) => [url, opts?.method, new Headers(opts?.headers).get('X-CSRF-Token')])).toEqual([
      ['/api/session', 'GET', null], ['/api/session', 'POST', 'guest'],
      ['/api/captures/8/decision', 'PUT', 'owner'], ['/api/groups/10', 'DELETE', 'owner'],
      ['/api/session', 'DELETE', 'owner']
    ])
    for (const [, init] of requests) expect(init).toMatchObject({ credentials: 'same-origin', cache: 'no-store' })
    expect(JSON.parse(String(requests[2][1]?.body))).toEqual({ stars: 4, version: 2 })
    expect(client.headers['X-CSRF-Token']).toBe('')
  })

  it('invalidates an expired session once even if multiple concurrent reads fail', async () => {
    const expired = vi.fn()
    const client = new Client(expired, async () => new Response(null, { status: 401 }))
    const results = await Promise.allSettled([client.sources(), client.imports(), client.stats()])
    expect(results.every(result => result.status === 'rejected')).toBe(true)
    expect(expired).toHaveBeenCalledOnce()
  })

  it('does not redirect a rejected password, display raw server errors, or consume failed plans', async () => {
    const expired = vi.fn()
    const transport = vi.fn<typeof fetch>()
      .mockResolvedValueOnce(new Response(null, { status: 401 }))
      .mockResolvedValueOnce(Response.json({ code: 'planExpired', detail: 'private' }, { status: 409 }))
      .mockResolvedValueOnce(Response.json({ id: 5 }, { status: 202 }))
    const client = new Client(expired, transport)
    await expect(client.session('no')).rejects.toMatchObject({ status: 401 })
    expect(expired).not.toHaveBeenCalled()
    const result = await client.start('opaqueToken', 'repeat').catch(failure)
    expect(result).toContain('План устарел')
    expect(result).not.toContain('private')
    await client.start('opaqueToken', 'repeat')
    expect(transport.mock.calls[1][1]?.body).toBe(transport.mock.calls[2][1]?.body)
    expect(failure(new ApiError(400, 'neverTrustServerText'))).not.toContain('neverTrustServerText')
  })

  it('encodes all paths, opaque pagination cursors, and owner-entered filters', async () => {
    const transport = vi.fn<typeof fetch>().mockResolvedValue(Response.json({ folders: [] }))
    const client = new Client(vi.fn(), transport)
    await client.folders('usb/1', 'Фото & №1/Серия+2')
    const request = new URL(String(transport.mock.calls[0][0]), 'http://localhost')
    expect(request.pathname).toBe('/api/sources/usb%2F1/folders')
    expect(request.searchParams.get('path')).toBe('Фото & №1/Серия+2')
    const url = new URL(pageUrl({ grouped: false, after: 'a+/=', tag: 'С & Д', search: '', batchId: 7 }), 'http://localhost')
    expect(Object.fromEntries(url.searchParams)).toEqual({ after: 'a+/=', tag: 'С & Д', batchId: '7' })
  })
})
