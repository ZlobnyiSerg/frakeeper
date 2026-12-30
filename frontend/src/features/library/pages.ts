import type { Client, Filters } from '../../lib/api/client'
import type { Capture, Page } from '../../lib/api/contracts'

export type PageAction = 'reset' | 'append' | 'refresh'

export async function pageThrough(client: Pick<Client, 'captures'>, action: PageAction, previous: Page,
  filters: Filters, signal: AbortSignal): Promise<Page> {
  const size = filters.limit ?? 60
  const depth = action === 'refresh' ? Math.max(1, Math.ceil(previous.items.length / size)) : 1
  const seen = new Map<number, Capture>()
  if (action === 'append') for (const item of previous.items) seen.set(item.id, item)
  let after = action === 'append' ? previous.next : null
  for (let i = 0; i < depth; i++) {
    const response = await client.captures({ ...filters, after: after ?? undefined }, signal)
    signal.throwIfAborted()
    for (const item of response.items) seen.set(item.id, item)
    after = response.next
    if (!after) break
  }
  return { items: [...seen.values()], next: after }
}
