import { createContext } from 'svelte'
import type { Client } from './api/client'
import type { Batch, Source, Stats } from './api/contracts'
import { watchProgress } from './api/progress'
import { batchActive, failure } from './format'

export const [getWorkspace, setWorkspace] = createContext<WorkspaceModel>()

interface Message {
  text: string
  error: boolean
  target?: string
  label?: string
}

export class WorkspaceModel {
  sources = $state.raw<Source[]>([])
  batches = $state.raw<Batch[]>([])
  stats = $state.raw<Stats | null>(null)
  ready = $state(false)
  live = $state(false)
  problem = $state('')
  message = $state.raw<Message | null>(null)
  active = $derived(this.batches.filter(batchActive))
  #timer?: ReturnType<typeof setTimeout>
  #poll?: ReturnType<typeof setTimeout>
  #progressTimer?: ReturnType<typeof setTimeout>
  #reloading = false
  #queued = false
  #closed = false
  #listeners: (() => void)[] = []

  constructor(readonly client: Client) {}

  sourceName(id: string) {
    return this.sources.find(s => s.id === id)?.name ?? id
  }

  notify(text: string, target?: string, label?: string) {
    this.#toast({ text, error: false, target, label })
  }

  report(error: unknown) {
    this.#toast({ text: failure(error), error: true })
  }

  #toast(message: Message) {
    if (this.#closed) return
    clearTimeout(this.#timer)
    this.message = message
    this.#timer = setTimeout(() => this.message = null, message.error ? 8000 : 5000)
  }

  // Signals are hints only. Incomplete batches keep polling even when the hub is connected.
  start() {
    const onVisible = () => { if (!document.hidden) void this.refresh() }
    document.addEventListener('visibilitychange', onVisible)
    const stop = watchProgress(
      this.client.headers,
      (batchId, version) => {
        if (this.batches.some(b => b.id === batchId && b.version >= version)) return
        if (!this.#progressTimer) {
          this.#progressTimer = setTimeout(() => {
            this.#progressTimer = undefined
            void this.refresh()
          }, 320)
        }
      },
      live => {
        this.live = live
        if (live) void this.refresh()
        else this.#schedule()
      }
    )
    void this.refresh()
    return () => {
      this.#closed = true
      document.removeEventListener('visibilitychange', onVisible)
      clearTimeout(this.#timer)
      clearTimeout(this.#poll)
      clearTimeout(this.#progressTimer)
      stop()
    }
  }

  #schedule() {
    clearTimeout(this.#poll)
    if (this.#closed) return
    const delay = this.active.length || this.stats?.pending ? 2400 : this.live && !this.problem ? 30_000 : 9_000
    this.#poll = setTimeout(() => {
      if (document.hidden) this.#schedule()
      else void this.refresh()
    }, delay)
  }

  onRefresh(fn: () => void) {
    this.#listeners.push(fn)
    return () => { this.#listeners = this.#listeners.filter(listener => listener !== fn) }
  }

  async refresh() {
    if (this.#closed) return
    if (this.#reloading) {
      this.#queued = true
      return
    }
    this.#reloading = true
    try {
      const [sources, batches, stats] = await Promise.all([this.client.sources(), this.client.imports(), this.client.stats()])
      if (this.#closed) return
      this.sources = sources
      this.batches = batches
      this.stats = stats
      this.problem = ''
      if (this.ready) for (const refresh of this.#listeners) refresh()
    } catch (reason) {
      this.problem = failure(reason)
    } finally {
      this.ready = true
      this.#reloading = false
      if (this.#queued) {
        this.#queued = false
        void this.refresh()
      } else this.#schedule()
    }
  }
}
