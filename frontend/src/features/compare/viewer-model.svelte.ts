import { ApiError, type Client } from '../../lib/api/client'
import type { CaptureDetail, Decision } from '../../lib/api/contracts'
import { failure } from '../../lib/format'

export type Change = Omit<Decision, 'version'>
export type Side = 'left' | 'right'

export class ViewerModel {
  left = $state.raw<CaptureDetail | null>(null)
  right = $state.raw<CaptureDetail | null>(null)
  selected = $state<Side>('left')
  current = $derived(this.selected === 'right' ? this.right : this.left)
  loading = $state(false)
  saving = $state(false)
  error = $state('')
  notice = $state('')
  changed = false
  #controller?: AbortController
  #timer?: ReturnType<typeof setTimeout>
  #again?: ReturnType<typeof setTimeout>
  #disposed = false

  constructor(private readonly client: Client) {}

  close() {
    this.#disposed = true
    this.#controller?.abort()
    clearTimeout(this.#timer)
    clearTimeout(this.#again)
  }

  inform(message: string) {
    if (this.#disposed) return
    this.notice = message
    clearTimeout(this.#timer)
    this.#timer = setTimeout(() => this.notice = '', 3200)
  }

  async show(leftId: number, rightId?: number) {
    if (this.saving) return
    this.loading = true
    this.error = ''
    this.notice = ''
    this.selected = 'left'
    this.left = null
    this.right = null
    clearTimeout(this.#again)
    try { await this.#read(leftId, rightId) }
    catch (reason) { this.error = failure(reason) }
  }

  async #read(leftId: number, rightId?: number) {
    if (this.#disposed) return
    this.#controller?.abort()
    const { signal } = this.#controller = new AbortController()
    try {
      const [left, right] = await Promise.all([
        this.client.capture(leftId, signal),
        rightId ? this.client.capture(rightId, signal) : null
      ])
      if (signal.aborted) return
      this.left = left
      this.right = right
    } catch (reason) {
      if (!signal.aborted) throw reason
    } finally { if (!signal.aborted) this.loading = false }
  }

  async #save(update: (detail: CaptureDetail) => Promise<CaptureDetail | void>, message = '') {
    if (this.saving || !this.current || !this.left) return false
    this.#controller?.abort()
    this.saving = true
    this.error = ''
    this.notice = ''
    const leftId = this.left.capture.id
    const rightId = this.right?.capture.id
    try {
      const detail = await update(this.current)
      this.changed = true
      if (detail) this[this.selected] = detail
      if (!detail || rightId) await this.#read(leftId, rightId)
      if (message) this.inform(message)
      return true
    } catch (reason) {
      this.error = failure(reason)
      if (reason instanceof ApiError && reason.status === 409) {
        try { await this.#read(leftId, rightId) }
        catch (refreshError) { this.error = failure(refreshError) }
      }
      return false
    } finally { this.saving = false }
  }

  decide(patch: Change) {
    return this.#save(({ capture }) => this.client.decide(capture.id, { version: capture.version, ...patch }))
  }

  undo() {
    return this.#save(({ capture }) => this.client.undo(capture.id), 'Решение отменено')
  }

  relation(id: number, confirm: boolean) {
    return this.#save(() => this.client.variant(id, confirm ? 'Confirmed' : 'Dismissed'),
      confirm ? 'Связь подтверждена' : 'Связь отклонена')
  }

  split(id: number) {
    return this.#save(() => this.client.split(id), 'Серия разделена')
  }

  async analyze() {
    const current = this.current?.capture
    if (!current) return
    const saved = await this.#save(() => this.client.analyze(current.id), 'Анализ поставлен в очередь')
    if (!saved) return
    let tries = 0
    clearTimeout(this.#again)
    const check = async () => {
      if (this.#disposed || !this.left || this.current?.capture.id !== current.id) return
      try {
        if (!this.saving) await this.#read(this.left.capture.id, this.right?.capture.id)
        if (this.current?.capture.version !== current.version) return
        if (++tries < 12) this.#again = setTimeout(check, 2500)
      } catch (reason) { this.error = failure(reason) }
    }
    this.#again = setTimeout(check, 1500)
  }
}
