<script lang="ts">
  import { AlertTriangle, Crown, ImageOff } from '@lucide/svelte'
  import type { CaptureDetail } from '../../lib/api/contracts'
  import { originalUrl, previewUrl } from '../../lib/api/client'
  import { duration, label, verdictName } from '../../lib/format'

  interface Props {
    detail: CaptureDetail
    pinned?: number | null
    compare: boolean
    active: boolean
    scale: number
    offset: { x: number; y: number }
    onpan: (x: number, y: number) => void
    onselect: () => void
  }
  let { detail, pinned, compare, active, scale, offset, onpan, onselect }: Props = $props()
  let capture = $derived(detail.capture)
  let id = $derived(pinned ?? capture.assetId)
  let asset = $derived(detail.assets.find(a => a.id === id))
  let brokenPreview = $state<number | null>(null)
  let brokenOriginal = $state<number | null>(null)
  let canLoadOriginal = $derived(asset?.kind === 'Jpeg' && asset.available && brokenOriginal !== id)
  let ready = $derived((asset?.hasPreview ?? capture.hasPreview) && brokenPreview !== id)
  let useOriginal = $derived(canLoadOriginal && (scale > 1 || !ready))
  let pan: { x: number; y: number; width: number; height: number } | null = null

  function begin(event: PointerEvent & { currentTarget: HTMLButtonElement }) {
    if (scale === 1 || !event.isPrimary) return
    onselect()
    event.currentTarget.setPointerCapture(event.pointerId)
    const { width, height } = event.currentTarget.getBoundingClientRect()
    pan = { x: event.clientX - offset.x * width, y: event.clientY - offset.y * height, width, height }
  }

  function move(event: PointerEvent) {
    if (!pan || !event.isPrimary) return
    onpan((event.clientX - pan.x) / pan.width, (event.clientY - pan.y) / pan.height)
  }

</script>

<div class={['frame', compare && active && 'active']}>
  {#if capture.video}
    {#if asset?.available && brokenOriginal !== id}
      <!-- svelte-ignore a11y_media_has_caption (Local camera footage has no separate caption track.) -->
      <video src={originalUrl(id)} controls preload="metadata" playsinline
        poster={asset.hasPreview ? previewUrl(id) : undefined}
        onerror={() => brokenOriginal = id}></video>
    {:else}
      <div role="status" class="unavailable">
        <AlertTriangle size={32} />
        <p>{asset?.available ? 'Браузер не смог открыть видео.' : 'Видео недоступно.'}</p>
        <span>{asset?.codec ?? 'MP4'}{asset?.duration ? ' · ' + duration(asset.duration) : ''}</span>
      </div>
    {/if}
  {:else}
    <button class={{ zoomed: scale > 1 }} aria-label={'Выбрать ' + capture.name}
      aria-pressed={compare ? active : undefined} disabled={!compare && scale === 1}
      onclick={onselect} onpointerdown={begin} onpointermove={move} onlostpointercapture={() => pan = null}>
      {#if useOriginal || ready}
        <img src={useOriginal ? originalUrl(id) : previewUrl(id)} alt={capture.name} draggable="false"
          style:transform={`translate(${offset.x * 100}%, ${offset.y * 100}%) scale(${scale})`}
          onerror={() => { if (useOriginal) brokenOriginal = id; else brokenPreview = id }}/>
      {:else}
        <span class="unavailable">
          <ImageOff size={32}/>
          {label(asset?.issue ?? null, 'Превью недоступно')}
        </span>
      {/if}
    </button>
  {/if}
  {#if compare}
    <span class="caption">
      {#if capture.leader}<Crown class="accent" size={15}/>{/if}
      <strong class="ellipsis">{capture.name}</strong>
      <span>{verdictName[capture.verdict]}</span>
      {#if capture.score !== null}<b>{Math.round(capture.score)}/100</b>{/if}
    </span>
  {/if}
  {#if pinned}<span class="pinned">Версия альбома</span>{/if}
</div>

<style>
  .frame { position: relative; flex: 1; min-height: 0; min-width: 0; display: grid; overflow: hidden; background: #0a0c0e; }
  .active::after { content: ''; position: absolute; inset: 0; border: 2px solid var(--accent); pointer-events: none; z-index: 1; }
  button, video { position: absolute; width: 100%; height: 100%; inset: 0; }
  button { outline-offset: -3px; }
  button:disabled { opacity: 1; cursor: default; }
  button.zoomed { cursor: grab; touch-action: none; }
  button.zoomed:active { cursor: grabbing; }
  img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: contain; user-select: none; }
  .unavailable { display: grid; gap: 12px; align-content: center; justify-items: center; padding: 18px; color: var(--muted); font-size: 13px; }
  .caption, .pinned { pointer-events: none; position: absolute; display: flex; gap: 12px; align-items: center; background: #0a0c0edb; padding: 8px 11px; font-size: 12px; color: var(--muted); border-radius: 7px; }
  .caption { left: 12px; right: 12px; bottom: 12px; }
  .caption strong { flex: 1; color: var(--text); }
  .caption b { color: var(--accent); }
  .pinned { top: 10px; left: 10px; }
  @media (max-width: 760px) {
    .caption { bottom: 6px; left: 8px; right: 8px; font-size: 11px; }
    .caption span { display: none; }
  }
</style>
