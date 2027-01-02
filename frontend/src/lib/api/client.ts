import type {
  Album, AlbumDetail, AlbumEdit, AlbumShare, Batch, CaptureDetail, Decision, Folder, Gallery, ImportRequest, ShareMode,
  Page, Preview, Session, Settings, Source, Stats, Verdict
} from './contracts'

export interface Filters {
  day?: string
  camera?: string
  tag?: string
  verdict?: Verdict
  search?: string
  grouped?: boolean
  batchId?: number
  limit?: number
  after?: string
}

export class ApiError extends Error {
  constructor(public readonly status: number, public readonly code?: string) {
    super(code ?? `HTTP ${status}`)
  }
}

export function previewUrl(assetId: number) {
  return `/api/media/${assetId}/preview`
}

export function originalUrl(assetId: number) {
  return `/api/media/${assetId}/original`
}

export function galleryMediaUrl(link: string, position: number, kind: 'preview' | 'video' = 'preview') {
  return `/api/shared/${encodeURIComponent(link)}/${position}/${kind}`
}

export function pageUrl(filters: Filters) {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(filters)) {
    if (value !== undefined && value !== '' && value !== false) params.set(key, String(value))
  }
  return '/captures' + (params.size ? `?${params}` : '')
}

export class Client {
  #csrfToken = ''
  #generation = 0

  constructor(
    private readonly expired: () => void,
    private readonly transport: typeof fetch = (path, init) => fetch(path, init)
  ) {}

  get headers() {
    return { 'X-CSRF-Token': this.#csrfToken }
  }

  private async request<T>(path: string, method = 'GET', body?: unknown, signal?: AbortSignal, timeout = 20_000): Promise<T> {
    const generation = this.#generation
    const deadline = AbortSignal.timeout(timeout)
    const response = await this.transport('/api' + path, {
      method,
      signal: signal ? AbortSignal.any([signal, deadline]) : deadline,
      cache: 'no-store',
      credentials: 'same-origin',
      headers: {
        Accept: 'application/json',
        ...(method === 'GET' ? {} : this.headers),
        ...(body !== undefined ? { 'Content-Type': 'application/json' } : {})
      },
      body: body === undefined ? undefined : JSON.stringify(body)
    })

    if (!response.ok) {
      if (response.status === 401 && path !== '/session' && generation === this.#generation) {
        this.#generation++
        this.#csrfToken = ''
        this.expired()
      }
      const problem = await response.json().catch(() => undefined)
      throw new ApiError(response.status, typeof problem?.code === 'string' ? problem.code : undefined)
    }
    const text = response.status === 204 ? '' : await response.text()
    return (text ? JSON.parse(text) : undefined) as T
  }

  async session(password?: string) {
    const session = password === undefined
      ? await this.request<Session>('/session')
      : await this.request<Session>('/session', 'POST', { password })
    this.#generation++
    this.#csrfToken = session.csrfToken
    return session
  }

  async logout() {
    await this.request<void>('/session', 'DELETE')
    this.#generation++
    this.#csrfToken = ''
  }

  sources = () => this.request<Source[]>('/sources')
  watch = (source: Source, enabled: boolean, mode: Source['mode']) =>
    this.request<Source>(`/sources/${encodeURIComponent(source.id)}/watch`, 'PUT', { enabled, mode })
  folders = (sourceId: string, path: string, signal?: AbortSignal) =>
    this.request<Folder>(`/sources/${encodeURIComponent(sourceId)}/folders?${new URLSearchParams({ path })}`, 'GET', undefined, signal)
  preview = (request: ImportRequest, signal?: AbortSignal) =>
    this.request<Preview>('/imports/preview', 'POST', request, signal, 30 * 60_000)
  start = (token: string, requestId: string) => this.request<Batch>('/imports', 'POST', { token, requestId })
  imports = () => this.request<Batch[]>('/imports')
  batch = (id: number) => this.request<Batch>(`/imports/${id}`)
  retry = (id: number) => this.request<Batch>(`/imports/${id}/retry`, 'POST', {})

  captures = (filters: Filters, signal?: AbortSignal) =>
    this.request<Page>(pageUrl(filters), 'GET', undefined, signal)
  capture = (id: number, signal?: AbortSignal) =>
    this.request<CaptureDetail>(`/captures/${id}`, 'GET', undefined, signal)
  decide = (id: number, decision: Decision) =>
    this.request<CaptureDetail>(`/captures/${id}/decision`, 'PUT', decision)
  undo = (id: number) => this.request<CaptureDetail>(`/captures/${id}/undo`, 'POST', {})
  analyze = (id: number) => this.request<void>(`/captures/${id}/reanalyze`, 'POST', {})
  variant = (id: number, state: 'Confirmed' | 'Dismissed') =>
    this.request<void>(`/variants/${id}`, 'PUT', { state })
  combine = (ids: number[]) => this.request<void>('/groups', 'POST', { ids })
  split = (id: number) => this.request<void>(`/groups/${id}`, 'DELETE')

  albums = () => this.request<Album[]>('/albums')
  album = (id: number) => this.request<AlbumDetail>(`/albums/${id}`)
  createAlbum = (name: string) => this.request<AlbumDetail>('/albums', 'POST', { name })
  updateAlbum = (id: number, edit: AlbumEdit) => this.request<AlbumDetail>(`/albums/${id}`, 'PUT', edit)
  removeAlbum = (id: number) => this.request<void>(`/albums/${id}`, 'DELETE')
  albumShare = (id: number) => this.request<AlbumShare>(`/albums/${id}/share`)
  setAlbumShare = (id: number, version: number, mode: ShareMode, includeVideos: boolean, password?: string) =>
    this.request<AlbumShare>(`/albums/${id}/share`, 'PUT', { version, mode, includeVideos, password })

  async gallery(link: string) {
    const gallery = await this.request<Gallery>(`/shared/${encodeURIComponent(link)}`)
    this.#csrfToken = gallery.csrfToken ?? ''
    return gallery
  }
  unlock = (link: string, password: string) =>
    this.request<void>(`/shared/${encodeURIComponent(link)}/unlock`, 'POST', { password })

  stats = () => this.request<Stats>('/stats')
  verify = () => this.request<void>('/storage/verify', 'POST', {})
  snapshot = () => this.request<void>('/storage/snapshot', 'POST', {})
  settings = () => this.request<Settings>('/settings')
  updateSettings = (burstGapSeconds: number) => this.request<Settings>('/settings', 'PUT', { burstGapSeconds })
}
