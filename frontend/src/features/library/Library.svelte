<script lang="ts">
  import { onMount } from 'svelte'
  import {
    Album, ArrowLeft, ChevronDown, CircleAlert, Columns2, Grid2X2, Grid3X3, Layers2, ListFilter,
    LoaderCircle, RefreshCw, Search, SearchX, X
  } from '@lucide/svelte'
  import type { Capture, Verdict } from '../../lib/api/contracts'
  import type { Filters } from '../../lib/api/client'
  import { failure, shots, verdictName, verdicts } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import AlbumPicker from '../albums/AlbumPicker.svelte'
  import Viewer from '../compare/Viewer.svelte'
  import { organize, toggle } from './selection'
  import { pageThrough, type PageAction } from './pages'
  import Empty from './Empty.svelte'
  import Tile from './Tile.svelte'

  interface Props { series: boolean; review: boolean; batchId?: number }
  let { series, review, batchId }: Props = $props()

  const model = getWorkspace()
  let list = $state.raw<Capture[]>([])
  let next = $state<string | null>(null)
  let showFilters = $state(false)
  let density = $state<'normal' | 'large'>('normal')
  let day = $state('')
  let undated = $state(false)
  let camera = $state('')
  let tag = $state('')
  let verdict = $state<Verdict | ''>('')
  let search = $state('')
  let activeFilters = $derived([day || undated, camera, tag, verdict].filter(Boolean).length)
  let filtered = $derived(Boolean(search.trim() || activeFilters))
  let title = $derived(series ? 'Серии' : review ? 'На проверку' : batchId ? `Импорт #${batchId}` : 'Все кадры')
  let groups = $derived(organize(list, series))
  let ordered = $derived(series ? groups.flatMap(group => group.items) : list)
  let visibleIds = $derived(ordered.map(item => item.id))
  let selected = $state.raw<number[]>([])
  let checked = $derived(new Set(selected))
  let selectedCaptures = $derived(ordered.filter(item => checked.has(item.id)))
  let hasVideo = $derived(selectedCaptures.some(item => item.video))
  let opened = $state.raw<number[]>([])
  let albumPicker = $state(false)
  let error = $state('')
  let loading = $state(true)
  let adding = $state(false)
  let combining = $state(false)
  let anchor: number | null = null
  let controller: AbortController | undefined
  let timer: ReturnType<typeof setTimeout>
  let suspended = false
  let dirty = false

  const clear = () => { selected = []; anchor = null }

  function select(id: number, range: boolean) {
    selected = toggle(ordered, selected, id, range ? anchor : null)
    if (!range) anchor = id
  }

  async function load(kind: PageAction) {
    if (kind === 'refresh' && (loading || adding || suspended || opened.length || albumPicker || selected.length)) {
      dirty = true
      return
    }
    dirty = false
    controller?.abort()
    const { signal } = controller = new AbortController()
    loading = kind === 'reset'
    adding = kind === 'append'
    if (loading) {
      list = []
      next = null
      clear()
    }
    error = ''
    const filters: Filters = {
      day: undated ? 'undated' : day,
      camera, tag, search: search.trim(), verdict: review ? 'Review' : verdict || undefined,
      grouped: series, batchId, limit: 60
    }
    try {
      const response = await pageThrough(model.client, kind, { items: list, next }, filters, signal)
      if (signal.aborted) return
      if (kind === 'refresh' && (opened.length || albumPicker || selected.length)) {
        dirty = true
        return
      }
      list = response.items
      next = response.next
    } catch (reason) {
      if (!signal.aborted) error = failure(reason)
    } finally {
      if (!signal.aborted) {
        loading = false
        adding = false
      }
    }
  }

  function searchSoon() {
    clearTimeout(timer)
    suspended = true
    timer = setTimeout(reset, 300)
  }

  function reset() {
    clearTimeout(timer)
    suspended = false
    void load('reset')
  }

  function resetFilters() {
    day = ''
    undated = false
    camera = ''
    tag = ''
    verdict = ''
    search = ''
    reset()
  }

  function release() {
    clear()
    if (dirty) void load('refresh')
  }

  function escape(event: KeyboardEvent) {
    if (event.key === 'Escape' && !document.querySelector('dialog[open]')) release()
  }

  async function combine() {
    if (combining || selected.length < 2) return
    combining = true
    try {
      await model.client.combine(selected)
      clear()
      model.notify('Кадры объединены в серию', '#series', 'К сериям')
      await load('refresh')
      void model.refresh()
    } catch (reason) { model.report(reason) }
    finally { combining = false }
  }

  function closeViewer(changed: boolean) {
    opened = []
    if (changed) clear()
    if (changed || dirty) void load('refresh')
    if (changed) void model.refresh()
  }

  onMount(() => {
    void load('reset')
    const off = model.onRefresh(() => { void load('refresh') })
    return () => {
      controller?.abort()
      clearTimeout(timer)
      off()
    }
  })
</script>

<svelte:window onkeydown={escape} />

<div class={['view', selected.length && 'choosing']}>
  {#if batchId}<a class="link back" href={'#imports/' + batchId}><ArrowLeft size={15}/>Отчёт об импорте</a>{/if}
  <div class="view-head">
    <div>
      <h1>{title}</h1>
      {#if series}
        <p>Похожие снимки, сделанные рядом по времени.</p>
      {:else if review}
        <p>Кадры, которым нужен ваш выбор.</p>
      {:else if !batchId && model.stats?.captures}
        <p>{shots(model.stats.captures)}</p>
      {/if}
    </div>
    {#if model.stats?.captures || list.length || filtered}
      <div class="tools">
        <div class="search">
          <Search size={16}/>
          <input type="search" placeholder="Поиск по имени" aria-label="Поиск по имени" bind:value={search}
            oninput={searchSoon} onkeydown={event => { if (event.key === 'Enter') reset() }}/>
        </div>
        <button class={['btn', (showFilters || activeFilters > 0) && 'active']}
          onclick={() => showFilters = !showFilters} aria-expanded={showFilters} aria-label="Фильтры">
          <ListFilter size={17}/><span>Фильтры</span>{#if activeFilters}{activeFilters}{/if}
        </button>
        <div class="density">
          <button class={['icon flat', density === 'normal' && 'active']} aria-label="Обычные миниатюры"
            title="Обычные миниатюры" aria-pressed={density === 'normal'} onclick={() => density = 'normal'}><Grid3X3 size={17}/></button>
          <button class={['icon flat', density === 'large' && 'active']} aria-label="Крупные миниатюры"
            title="Крупные миниатюры" aria-pressed={density === 'large'} onclick={() => density = 'large'}><Grid2X2 size={17}/></button>
        </div>
        <button class="icon" aria-label="Обновить кадры" title="Обновить кадры" disabled={loading || adding} onclick={() => {
          clear()
          void load('refresh')
        }}><RefreshCw size={16}/></button>
      </div>
    {/if}
  </div>

  {#if showFilters}
    <div class="filters">
      <label class="field">Дата съёмки
        <input type="date" disabled={undated} value={day} onchange={event => { day = event.currentTarget.value; reset() }}/>
      </label>
      <label class="field">Камера
        <select value={camera} onchange={event => { camera = event.currentTarget.value; reset() }}>
          <option value="">Все камеры</option>
          {#each model.stats?.cameras ?? [] as entry (entry.name)}<option value={entry.name}>{entry.name}</option>{/each}
        </select>
      </label>
      <label class="field">Метка
        <select value={tag} onchange={event => { tag = event.currentTarget.value; reset() }}>
          <option value="">Все метки</option>
          {#each model.stats?.tags ?? [] as entry (entry)}<option value={entry}>{entry}</option>{/each}
        </select>
      </label>
      {#if !review}
        <label class="field">Статус
          <select value={verdict} onchange={event => { verdict = event.currentTarget.value as Verdict | ''; reset() }}>
            <option value="">Все статусы</option>
            {#each verdicts as item (item)}<option value={item}>{verdictName[item]}</option>{/each}
          </select>
        </label>
      {/if}
      <label class="row undated">
        <input type="checkbox" checked={undated} onchange={event => { undated = event.currentTarget.checked; day = ''; reset() }}/>
        Без даты
      </label>
      {#if filtered}<button class="link" onclick={resetFilters}><X size={15}/>Сбросить</button>{/if}
    </div>
  {/if}
  {#if error}
    <div class="notice bad" role="alert">
      <CircleAlert size={18}/><p>{error}</p><button class="link" onclick={reset}>Повторить</button>
    </div>
  {/if}
  {#if loading}
    <p class="loading" role="status"><LoaderCircle class="spin" size={18}/>Загружаем кадры…</p>
  {:else if !error && !list.length && !filtered && !series && !review && !batchId}
    <Empty />
  {:else if !error && !list.length}
    <section class="nothing">
      <SearchX size={32} class="muted"/>
      {#if filtered}
        <h2>Кадров не найдено</h2>
        <button class="btn" onclick={resetFilters}>Сбросить фильтры</button>
      {:else}
        <h2>{series ? 'Серий пока нет' : review ? 'Все кадры проверены' : 'Кадры пока не готовы'}</h2>
        <a class="link" href="#library">Все кадры</a>
      {/if}
    </section>
  {:else}
    {#each groups as group (group.key)}
      <section>
        <div class="group-head between">
          <div class="row">
            <h2>{group.title}</h2>
            <span class="quiet">{series ? group.day + ' · ' : ''}{shots(group.items.length)}</span>
          </div>
          <button class="link" aria-label={'Выбрать кадры · ' + group.title}
            onclick={() => selected = [...new Set([...selected, ...group.items.map(item => item.id)])]}>Выбрать</button>
        </div>
        <div class={['tiles', density === 'large' && 'large']}>
          {#each group.items as item (item.id)}
            <Tile capture={item} selected={checked.has(item.id)} choosing={selected.length > 0}
              onopen={() => opened = [item.id]} ontoggle={range => select(item.id, range)} />
          {/each}
        </div>
      </section>
    {/each}
    {#if next}
      <div class="more"><button class="btn" disabled={adding} onclick={() => load('append')}>
        {#if adding}<LoaderCircle class="spin" size={15}/>{:else}<ChevronDown size={16}/>{/if}Показать ещё
      </button></div>
    {/if}
  {/if}
</div>

{#if selected.length}
  <div class="selection">
    <div class="between">
      <strong>{shots(selected.length)}</strong>
      <button class="link" onclick={() => selected = visibleIds}>Все на экране</button>
    </div>
    <div class="actions">
      {#if selected.length === 2 && !hasVideo}
        <button class="btn small" onclick={() => opened = selected}><Columns2 size={16}/>Сравнить</button>
      {/if}
      {#if selected.length >= 2 && !hasVideo}
        <button class="btn small" disabled={combining} onclick={combine}><Layers2 size={16}/>В серию</button>
      {/if}
      <button class="btn primary small" onclick={() => albumPicker = true}><Album size={16}/>В альбом</button>
      <button class="icon flat small" aria-label="Снять выделение" title="Снять выделение" onclick={release}><X size={17}/></button>
    </div>
  </div>
{/if}
{#if albumPicker}
  <AlbumPicker ids={selected} onclose={saved => { albumPicker = false; if (saved) release() }} />
{/if}
{#if opened.length}
  <Viewer initial={opened} ids={visibleIds} onclose={closeViewer} />
{/if}

<style>
  .view.choosing { padding-bottom: 170px; }
  .back { margin-bottom: 16px; }
  .tools { display: flex; gap: 8px; align-items: center; max-width: 100%; }
  .search { position: relative; min-width: 0; }
  .search :global(svg) { position: absolute; top: 50%; left: 13px; transform: translateY(-50%); color: var(--muted); }
  .search input[type="search"] { padding-left: 37px; font-size: 13px; width: clamp(186px, 19vw, 290px); background: var(--pane); }
  .density { display: flex; gap: 2px; padding: 3px; border: 1px solid var(--stroke); border-radius: 9px; background: var(--pane); }
  .density button { min-height: 31px; width: 32px; border-radius: 6px; }
  .density .active { background: var(--hover); border-color: transparent; color: var(--text); }
  .filters { display: flex; gap: 14px; align-items: flex-end; flex-wrap: wrap; padding: 18px; border: 1px solid var(--stroke); border-radius: var(--radius); background: var(--pane); margin-bottom: 25px; }
  .filters .field { font-size: 12px; min-width: 140px; width: fit-content; max-width: min(250px, 100%); flex: 1; }
  .filters .undated, .filters .link { min-height: 40px; font-size: 13px; }
  .group-head { margin: 0 0 13px; }
  .group-head .row { align-items: baseline; gap: 13px; flex-wrap: wrap; }
  h2 { font-size: 17px; }
  .group-head .link { font-size: 12px; }
  section + section { margin-top: 32px; }
  .tiles { display: grid; grid-template-columns: repeat(auto-fill, minmax(min(100%, 218px), 1fr)); gap: 10px; }
  .tiles.large { grid-template-columns: repeat(auto-fill, minmax(min(100%, 338px), 1fr)); }
  .nothing { display: flex; flex-direction: column; gap: 14px; align-items: center; padding: 15vh 0; text-align: center; }
  .more { display: flex; justify-content: center; margin-top: 24px; }
  .selection {
    position: fixed; bottom: calc(20px + var(--dock)); left: calc((100% + var(--nav-width)) / 2);
    z-index: 3; transform: translateX(-50%); background: #232729fa; border: 1px solid var(--strong);
    border-radius: 15px; padding: 13px 15px; width: max-content; max-width: calc(100vw - var(--nav-width) - 24px);
    display: flex; flex-wrap: wrap; justify-content: center; align-items: center; gap: 12px 24px;
    box-shadow: 0 12px 36px #0008;
  }
  .selection strong { font-size: 13px; }
  .selection .link { font-size: 12px; }
  .selection .actions { justify-content: center; }
  @media (max-width: 750px) {
    .tiles { grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 7px; }
    .tiles.large { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .tools { width: 100%; }
    .search { flex: 1; }
    .search input[type="search"] { width: 100%; }
    .tools .btn span { display: none; }
    .tools .btn { padding-inline: 9px; }
  }
  @media (max-width: 540px) {
    .tiles { grid-template-columns: repeat(2, minmax(0, 1fr)); }
    .tiles.large { grid-template-columns: minmax(0, 1fr); }
    .selection { bottom: calc(var(--dock) + 10px); padding: 10px 8px; gap: 6px; }
    .selection .btn { padding-inline: 8px; }
    .selection .actions { gap: 5px; }
    .group-head .row { gap: 3px 8px; }
    .group-head .quiet { font-size: 11px; }
    .group-head h2 { font-size: 15px; }
    .tools { gap: 5px; }
    .filters { padding: 12px; gap: 10px; }
    .filters .field { max-width: 100%; }
  }
</style>
