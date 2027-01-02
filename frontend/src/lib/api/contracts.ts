// All URLs below are relative to /api. Mutations need X-CSRF-Token from the current session.
// Non-success responses use ProblemDetails with an optional stable code extension.
// Routes returning no content use 204. Dates in the archive are local capture time strings,
// never convert those to the browser's timezone. Operational timestamps include an offset.

export interface Session {
  authenticated: boolean
  csrfToken: string
  generatedPassword: boolean
}
// GET /session -> Session, POST /session {password} -> Session, DELETE /session -> 204.

export type ImportMode = 'Copy' | 'Index' | 'Move'
export type MediaKind = 'Jpeg' | 'Raw' | 'Xmp' | 'Video' | 'Heif'
export type Verdict = 'Highlight' | 'Pick' | 'Review' | 'Alternative' | 'Reject'
export type Replica = 'None' | 'Pending' | 'Verified' | 'Missing' | 'Offline' | 'Damaged'
export type BatchState = 'Queued' | 'Running' | 'Completed' | 'Failed'

// GET /sources -> Source[]. Configured roots only. A watch covers the entire root.
// PUT /sources/{id}/watch {enabled:boolean, mode:ImportMode} -> Source.
export interface Source {
  id: string
  name: string
  online: boolean
  watching: boolean
  mode: ImportMode
  allowMove: boolean
  copyToS3?: boolean
  lastScanAt: string | null
  issue: string | null
}
// GET /sources/{id}/folders?path= -> Folder. path is relative, empty string for root.
export interface Folder {
  path: string
  folders: string[] // child names, no parent prefix
}
export interface ImportRequest {
  sourceId: string
  path: string
  mode: ImportMode
}
// POST /imports/preview ImportRequest -> Preview. No archive writes.
export interface PlanItem {
  path: string
  kind: MediaKind | null
  bytes: number
  captured: string | null // YYYY-MM-DDTHH:mm:ss[.fff], no offset
  offset: string | null // +03:00 etc.
  dateSource: string | null
  camera: string | null
  destination: string | null // relative to the archive, null for Index or skips
  action: 'New' | 'Duplicate' | 'Rename' | 'Skip'
  reason: string | null // machine-readable code
}
export interface Preview {
  token: string
  items: PlanItem[]
}
// POST /imports {token:string, requestId:string} -> 202 Batch (requestId = new UUID; retry with same)
// GET /imports -> Batch[] newest first. GET /imports/{id} -> Batch, includes issues.
// POST /imports/{id}/retry {} -> 202 Batch for retryable failures.
// SignalR /hubs/progress event "progress", payload {batchId:number,version:number}. Re-read over HTTP.
export interface Batch {
  id: number
  sourceId: string
  path: string
  mode: ImportMode
  state: BatchState
  createdAt: string
  total: number
  done: number
  added: number
  duplicates: number
  skipped: number
  failed: number
  captures: number
  issues: { path: string; code: string }[]
  version: number
}
export type GroupKind = 'Burst' | 'Bracket' | 'Uncertain'
// GET /captures?day=YYYY-MM-DD&camera=&tag=&verdict=&search=&after=&limit=60&batchId=&grouped=true
// All optional, limit 1..120. 'day=undated' selects undated. grouped=true selects series members.
// GET /captures/{id} -> CaptureDetail
// GET /media/{assetId}/preview (JPEG), /media/{assetId}/original (range requests for video).
export interface Capture {
  id: number
  name: string
  captured: string | null
  offset: string | null
  camera: string | null
  lens: string | null
  focalLength: number | null
  assetId: number // displayed media
  hasPreview: boolean
  kinds: MediaKind[]
  video: boolean
  score: number | null
  verdict: Verdict
  manual: boolean
  stars: number // 0..5
  tags: string[]
  groupId: number | null
  groupKind: GroupKind | null
  groupSize: number
  leader: boolean
  version: number
}
export interface Page {
  items: Capture[]
  next: string | null // opaque after cursor
}
export interface Asset {
  id: number
  kind: MediaKind
  name: string
  path: string
  managed: boolean
  sourceId: string
  available: boolean
  bytes: number
  width: number | null
  height: number | null
  codec: string | null
  duration: number | null
  replica: Replica
  issue: string | null
  hasPreview: boolean
  primary: boolean
}
export interface CaptureDetail {
  capture: Capture
  assets: Asset[]
  reasons: string[] // codes
  sharpness: number | null // 0..100
  clipping: number | null // percent
  iso: number | null
  aperture: number | null
  shutter: number | null // seconds
  dateSource: string | null
  canUndo: boolean
  variants: { id: number; other: Capture; state: 'Suggested' | 'Confirmed' }[] // relation id
  members: Capture[] // includes self if grouped
  sources: string[] // source names
}
// PUT /captures/{id}/decision Decision -> CaptureDetail. Only send fields that changed.
// POST /captures/{id}/undo {} -> CaptureDetail. POST /captures/{id}/reanalyze {} -> 202.
// PUT /variants/{relationId} {state:'Confirmed'|'Dismissed'} -> 204.
// POST /groups {ids:number[]} -> 204 (combine selected, >=2). DELETE /groups/{id} -> 204 (split).
export interface Decision {
  version: number
  stars?: number
  tags?: string[]
  verdict?: Verdict | 'Auto'
  primaryAssetId?: number
  displayAssetId?: number // own or confirmed variant
  makeLeader?: boolean // true only; protects owner's choice
}
// GET /albums -> Album[], GET /albums/{id} -> AlbumDetail.
// POST /albums {name:string} -> 201 AlbumDetail. DELETE /albums/{id} -> 204, metadata only.
// PUT /albums/{id} AlbumEdit -> AlbumDetail. Send complete ordered membership, no repeated captures.
// coverId is a capture id, assetId can pin a displayed version. null follows latest.
// item.capture reflects the pinned asset when set, item.assetId is the optional pin.
export interface Album {
  id: number
  name: string
  version: number
  count: number
  coverId: number | null
  coverAssetId: number | null
  shared?: boolean
  passwordProtected?: boolean
}

export type ShareMode = 'Private' | 'Link' | 'Password'
export interface AlbumShare {
  version: number
  url: string | null
  passwordProtected: boolean
  includeVideos: boolean
}
export interface GalleryItem {
  position: number
  video: boolean
  canPlay: boolean
}
export interface Gallery {
  locked: boolean
  name: string | null
  cover: number | null
  items: GalleryItem[]
  csrfToken: string | null
}
export interface AlbumDetail {
  album: Album
  items: { capture: Capture; assetId: number | null }[]
}
export interface AlbumEdit {
  name: string
  version: number
  coverId: number | null
  items: {captureId: number; assetId: number | null}[]
}
// GET /stats -> Stats. POST /storage/verify {} -> 202. POST /storage/snapshot {} -> 202.
// GET /settings -> Settings, PUT /settings {burstGapSeconds:number} -> Settings. Range 0.1..10.
export interface Settings {
  burstGapSeconds: number
}
export interface Stats {
  captures: number
  files: number
  bytes: number
  duplicates: number
  pending: number
  failed: number
  selected: number // Pick or Highlight
  manual: number
  groups: number
  undated: number
  cameras: {name: string; count: number}[]
  focalLengths: {name: string; count: number}[]
  tags: string[]
  backup: {
    configured: boolean
    online: boolean
    verified: number
    issues: number
    lastSnapshotAt: string | null
    issue: string | null
  }
}
