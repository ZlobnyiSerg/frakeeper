<script lang="ts">
  import { Check, Crown, Layers2, Play, Star } from '@lucide/svelte'
  import type { Capture } from '../../lib/api/contracts'
  import { groupName, verdictName } from '../../lib/format'
  import Preview from '../../lib/components/Preview.svelte'

  interface Props {
    capture: Capture
    selected?: boolean
    choosing?: boolean
    onopen: () => void
    ontoggle?: (range: boolean) => void
  }
  let { capture, selected = false, choosing = false, onopen, ontoggle }: Props = $props()
  let active = $derived(capture.verdict === 'Highlight' || capture.verdict === 'Pick')
  let details = $derived([
    verdictName[capture.verdict],
    capture.leader && 'Главный кадр',
    capture.groupKind && groupName[capture.groupKind] + ' · ' + capture.groupSize,
    capture.stars && 'Рейтинг ' + capture.stars,
    capture.video && 'MP4',
    capture.kinds.includes('Raw') && 'RAW'
  ].filter(Boolean).join(', '))

  function open(event: MouseEvent) {
    if (ontoggle && (choosing || event.shiftKey || event.ctrlKey || event.metaKey)) ontoggle(event.shiftKey)
    else onopen()
  }
</script>

<article class={['tile', selected && 'selected', choosing && 'choosing']}>
  <button class="open" onclick={open} aria-label={`${choosing ? 'Выбрать' : 'Открыть'} ${capture.name}`}
    aria-describedby={'card-note-' + capture.id} aria-pressed={choosing ? selected : undefined}>
    <Preview assetId={capture.assetId} ready={capture.hasPreview} video={capture.video}/>
    <span class="overlay"></span>
  </button>
  <span class="sr" id={'card-note-' + capture.id}>{details}</span>
  <div class="labels" aria-hidden="true">
    <span class="badges">
      {#if capture.groupKind}
        <span class="badge" title={groupName[capture.groupKind]}>
          {#if capture.leader}<Crown class="leader" size={13}/>{/if}
          <Layers2 size={12}/>{capture.groupSize}
        </span>
      {/if}
      {#if capture.video}<span class="badge"><Play size={11} fill="currentColor"/>MP4</span>
      {:else if capture.kinds.includes('Raw')}<span class="badge">RAW</span>{/if}
    </span>
    <span class="caption">
      <span class="name ellipsis">{capture.name}</span>
      <span class="marks">
        <span class={['verdict', active && 'keeper', capture.verdict === 'Reject' && 'reject']}>
          {verdictName[capture.verdict]}
        </span>
        {#if capture.stars}
          <span class="rating"><Star size={12} fill="currentColor"/>{capture.stars}</span>
        {/if}
        {#if capture.score !== null}<span class="score">{Math.round(capture.score)}<small>/100</small></span>{/if}
      </span>
    </span>
    {#if active || capture.stars}
      <span class="saved">
        {#if capture.stars}<Star size={12} fill="currentColor"/>{capture.stars}{/if}
        {#if active}<Check size={14} class="accent" strokeWidth={3}/>{/if}
      </span>
    {/if}
  </div>
  {#if ontoggle}
    <button class="check" aria-label={'Отметить ' + capture.name} aria-pressed={selected}
      onclick={event => ontoggle?.(event.shiftKey)}>
      <span>{#if selected}<Check size={14} strokeWidth={3}/>{/if}</span>
    </button>
  {/if}
</article>

<style>
  .tile { position: relative; min-width: 0; aspect-ratio: 3 / 2; overflow: hidden; border-radius: 9px; background: var(--raised); }
  .open, .overlay { position: absolute; inset: 0; width: 100%; height: 100%; outline-offset: -3px; border-radius: inherit; }
  .overlay { box-shadow: inset 0 0 0 1px #ffffff0f; background: linear-gradient(180deg,#0000001f, transparent 30%,transparent 66%,#00000022); }
  .tile.selected .overlay { box-shadow: inset 0 0 0 3px var(--accent); background: #bed68a16; }
  .labels { pointer-events: none; }
  .badges, .saved { position: absolute; display: flex; align-items: center; gap: 5px; }
  .badges { right: 9px; top: 9px; }
  .badge, .saved { border-radius: 5px; background: #0c0f13ba; color: #fff; font-size: 10px; height: 22px; font-weight: 720; line-height: 1; padding-inline: 7px; }
  .badge { display: inline-flex; align-items: center; gap: 4px; }
  .badge :global(.leader) { color: var(--accent); }
  .saved { bottom: 8px; left: 8px; color: #ffe4a6; transition: opacity .16s; }
  .caption {
    position: absolute; inset: auto 0 0; padding: 32px 13px 10px; text-align: left;
    background: linear-gradient(transparent, #090a0ed9 75%); color: #fff; opacity: 0; transition: opacity .16s;
  }
  .name { font-weight: 670; display: block; font-size: 12px; }
  .marks { display: flex; align-items: center; gap: 7px; margin-top: 2px; font-size: 11px; }
  .score { margin-left: auto; font-size: 12px; font-weight: 680; }
  .score small { color: #ffffffac; }
  .verdict { color: #dce1e6; }
  .verdict.keeper { color: var(--accent); }
  .verdict.reject { color: var(--danger); }
  .rating { display: inline-flex; align-items: center; gap: 4px; font-weight: 670; color: #ffe4a6; }
  .check { position: absolute; left: 0; top: 0; padding: 10px; opacity: 0; transition: opacity .14s; outline-offset: -3px; border-radius: 10px; }
  .check span { display: grid; place-items: center; height: 20px; width: 20px; background: #0c0f1385; border: 1.5px solid #fff9; border-radius: 6px; }
  .check:hover span { border-color: #fff; }
  .selected .check span { color: var(--accent-text); background: var(--accent); border-color: var(--accent); }
  .tile:focus-within .check, .tile:hover .check, .choosing .check, .selected .check { opacity: 1; }
  @media (hover: hover) {
    .tile:not(.choosing):is(:hover, :focus-within) .caption { opacity: 1; }
    .tile:not(.choosing):is(:hover, :focus-within) .saved { opacity: 0; }
  }
  @media (hover: none) { .check { opacity: 1; } }
  @media (max-width: 520px) {
    .tile { aspect-ratio: 1; }
    .badge { height: 19px; font-size: 9px; padding-inline: 4px; }
    .badges { top: 6px; right: 6px; gap: 2px; }
    .check { padding: 7px; }
  }
</style>
