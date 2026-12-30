<script lang="ts">
  import { onMount } from 'svelte'
  import {
    Album, ChevronLeft, ChevronRight, CircleAlert, Columns2, Info, LoaderCircle, Minus, Plus, Scan, X
  } from '@lucide/svelte'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import { showDialog } from '../../lib/components/dialog'
  import AlbumPicker from '../albums/AlbumPicker.svelte'
  import Details from './Details.svelte'
  import Frame from './Frame.svelte'
  import { ViewerModel, type Side } from './viewer-model.svelte'

  interface Props {
    initial: number[]
    ids: number[]
    pins?: Map<number, number | null>
    onclose: (changed: boolean) => void
  }
  let { initial, ids, pins, onclose }: Props = $props()
  const viewer = new ViewerModel(getWorkspace().client)
  let info = $state(true)
  let picker = $state(false)
  let scale = $state(1)
  let offset = $state.raw({ x: 0, y: 0 })
  let current = $derived(viewer.current?.capture)
  let index = $derived(current ? ids.indexOf(current.id) : -1)
  let compare = $derived(Boolean(viewer.right))
  let candidate = $derived.by(() => {
    if (!current || current.video) return undefined
    const peers = viewer.current?.members.filter(item => item.id !== current?.id && !item.video)
    return peers?.find(item => item.leader)?.id ?? peers?.[0]?.id ?? ids[index + 1] ?? ids[index - 1]
  })

  function pan(x: number, y: number) {
    const limit = (scale - 1) / 2
    const clamp = (n: number) => Math.max(-limit, Math.min(n, limit))
    offset = { x: clamp(x), y: clamp(y) }
  }
  function zoom(next: number) {
    scale = Math.max(1, Math.min(5, next))
    pan(offset.x, offset.y)
  }
  function show(id: number, other?: number) {
    if (viewer.saving) return
    zoom(1)
    void viewer.show(id, other)
  }
  function choose(side: Side) {
    if (!viewer.saving) viewer.selected = side
  }
  function pair(other?: number) {
    if (current && current.id !== other) show(current.id, other)
  }
  function close() {
    if (!viewer.saving) onclose(viewer.changed)
  }
  function step(direction: number) {
    if (compare) choose(direction < 0 ? 'left' : 'right')
    else if (index >= 0 && ids[index + direction]) show(ids[index + direction])
  }
  function keys(event: KeyboardEvent) {
    const target = event.target as HTMLElement
    if (!current || viewer.saving || picker || event.defaultPrevented || target.closest('input,textarea,select,video') ||
      target.closest('dialog') !== event.currentTarget || event.altKey || event.shiftKey) return
    if (event.ctrlKey || event.metaKey) {
      if (event.code === 'KeyZ' && viewer.current?.canUndo) {
        event.preventDefault()
        void viewer.undo()
      }
      return
    }
    if (event.key === 'ArrowLeft') step(-1)
    else if (event.key === 'ArrowRight') step(1)
    else if (/^[0-5]$/.test(event.key)) void viewer.decide({ stars: Number(event.key) })
    else if (event.code === 'KeyP') void viewer.decide({ verdict: 'Pick' })
    else if (event.code === 'KeyX') void viewer.decide({ verdict: 'Reject' })
    else if (event.code === 'KeyI') info = !info
    else if (event.key === '=' && !current.video) zoom(scale + .5)
    else if (event.key === '-' && !current.video) zoom(scale - .5)
    else return
    event.preventDefault()
  }

  onMount(() => {
    show(initial[0], initial[1])
    return () => {
      viewer.close()
    }
  })
</script>

<dialog {@attach showDialog} class="viewer" aria-label={compare ? 'Сравнение кадров' : 'Просмотр кадра'}
  oncancel={event => { event.preventDefault(); close() }} onkeydown={keys}>
  <header>
    <div class="row heading">
      <button class="icon flat" aria-label="Закрыть просмотр" title="Закрыть · Esc" disabled={viewer.saving} onclick={close}><X size={21}/></button>
      {#if compare}<strong class="ellipsis">Сравнение</strong>
      {:else if current}
        <strong class="ellipsis">{current.name}</strong>
        {#if index >= 0}<span class="quiet">{index + 1} / {ids.length}</span>{/if}
      {/if}
    </div>
    <div class="row tools">
      {#if current}
        {#if compare || candidate}
          <button class={['btn small', compare && 'active']} aria-pressed={compare} disabled={viewer.saving}
            aria-label={compare ? 'Один кадр' : 'Сравнить'} title={compare ? 'Один кадр' : 'Сравнить'}
            onclick={() => pair(compare ? undefined : candidate)}>
            <Columns2 size={16}/><span>{compare ? 'Один кадр' : 'Сравнить'}</span>
          </button>
        {/if}
        <button class="btn small" disabled={viewer.saving} aria-label="В альбом" title="В альбом" onclick={() => picker = true}>
          <Album size={16}/><span>В альбом</span>
        </button>
        <button class={['icon small', info && 'active']} title="Сведения · I" aria-label="Сведения о кадре" aria-pressed={info}
          onclick={() => info = !info}><Info size={17}/></button>
      {/if}
    </div>
  </header>

  <div class="workarea">
    <div class="stage">
      <div class={['frames', compare && 'pair']}>
        {#if viewer.loading}
          <p class="loading" role="status"><LoaderCircle class="spin" size={18}/>Открываем кадр…</p>
        {:else}
          {#each ['left','right'] as side (side)}
            {const detail = $derived(side === 'left' ? viewer.left : viewer.right)}
            {#if detail}
              {#key detail.capture.id}
                <Frame {detail} pinned={pins?.get(detail.capture.id)} {compare}
                  active={viewer.selected === side} {scale} {offset} onpan={pan}
                  onselect={() => choose(side === 'left' ? 'left' : 'right')}/>
              {/key}
            {/if}
          {/each}
        {/if}
      </div>
      {#if current}
        <div class="stage-tools">
          {#if !compare}
            <button class="icon flat small" aria-label="Предыдущий кадр" title="Предыдущий кадр · ←"
              disabled={index <= 0 || viewer.saving} onclick={() => step(-1)}><ChevronLeft size={18}/></button>
          {/if}
          {#if !current.video}
            <div class="row zoom">
              <button class="icon flat small" aria-label="Уменьшить" disabled={scale <= 1} onclick={() => zoom(scale - .5)}><Minus size={16}/></button>
              <span>{Math.round(scale * 100)}%</span>
              <button class="icon flat small" aria-label="Увеличить" disabled={scale >= 5} onclick={() => zoom(scale + .5)}><Plus size={16}/></button>
              <button class="icon flat small" title="Вписать" aria-label="Вписать" onclick={() => zoom(1)}><Scan size={16}/></button>
            </div>
          {/if}
          {#if !compare}
            <button class="icon flat small" aria-label="Следующий кадр" title="Следующий кадр · →"
              disabled={index < 0 || index >= ids.length - 1 || viewer.saving} onclick={() => step(1)}><ChevronRight size={18}/></button>
          {/if}
        </div>
      {/if}
    </div>
    {#if info && viewer.current}
      <aside>
        {#key viewer.current.capture.id}
          <Details {viewer} detail={viewer.current} onopen={show} oncompare={pair}/>
        {/key}
      </aside>
    {/if}
  </div>
  {#if viewer.error}
    <div class="feedback notice bad" role="alert">
      <CircleAlert size={18}/><span>{viewer.error}</span>
      <button class="icon flat small" aria-label="Закрыть сообщение" onclick={() => viewer.error = ''}><X size={15}/></button>
    </div>
  {:else if viewer.notice}
    <div class="feedback notice" role="status">{viewer.notice}</div>
  {/if}
  {#if picker && current}
    <AlbumPicker ids={[current.id]} onclose={saved => { picker = false; if (saved) viewer.inform('Кадр в альбоме') }}/>
  {/if}
</dialog>

<style>
  .viewer { width: 100vw; height: 100dvh; max-width: 100vw; max-height: 100dvh; margin: 0; padding: 0; background: #0a0c0e; color: var(--text); border: 0; overflow: hidden; overscroll-behavior: contain; }
  .viewer[open] { display: flex; flex-direction: column; }
  header { display: flex; justify-content: space-between; align-items: center; gap: 12px; padding: 11px 15px; background: var(--rail); border-bottom: 1px solid var(--stroke); }
  .heading { min-width: 0; }
  .heading strong { font-size: 13px; }
  .heading span { white-space: nowrap; }
  .workarea { display: flex; flex: 1; min-height: 0; min-width: 0; }
  .stage { flex: 1; min-width: 0; min-height: 0; display: flex; flex-direction: column; }
  .frames { flex: 1; min-height: 0; min-width: 0; display: flex; gap: 6px; padding: 12px; }
  .frames.pair { padding: 6px; }
  aside { width: clamp(312px, 24vw, 372px); background: var(--rail); border-left: 1px solid var(--stroke); overflow-y: auto; scrollbar-width: thin; }
  .stage-tools { display: flex; align-items: center; justify-content: center; gap: 24px; padding: 7px 12px calc(11px + env(safe-area-inset-bottom)); }
  .zoom { gap: 5px; background: var(--rail); border-radius: 9px; padding: 2px; color: var(--muted); font-size: 12px; }
  .zoom span { min-width: 38px; text-align: center; }
  .feedback { position: absolute; z-index: 3; left: 50%; top: 72px; transform: translateX(-50%); background: var(--raised); align-items: center; color: var(--text); width: max-content; max-width: 92vw; box-shadow: 0 5px 25px #0005; }
  .feedback.bad { color: var(--danger); background: #352623; padding-block: 6px; }
  @media (max-width: 860px) {
    .workarea { flex-direction: column; }
    aside { width: 100%; max-height: 42dvh; border-left: 0; border-top: 1px solid var(--stroke); padding-bottom: env(safe-area-inset-bottom); }
    .stage-tools { padding-block: 5px; }
    .frames { padding: 5px; }
    .heading span, .tools span { display: none; }
    header { padding: 6px 9px; }
  }
  @media (max-width: 640px) and (orientation: portrait) {
    .frames.pair { flex-direction: column; }
  }
  @media (max-height: 520px) and (orientation: landscape) {
    .workarea { flex-direction: row; }
    aside { max-height: 100%; width: 290px; }
  }
</style>
