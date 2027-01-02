<script lang="ts">
  import { onDestroy, onMount, untrack } from 'svelte'
  import {
    ArrowLeft, ArrowRight, ChevronRight, CircleAlert, Folder, FolderOpen, HardDrive,
    Info, LoaderCircle, RefreshCw, ScanSearch, TriangleAlert
  } from '@lucide/svelte'
  import type { Folder as Directory, ImportMode, Preview } from '../../lib/api/contracts'
  import { ApiError } from '../../lib/api/client'
  import { failure, files, modeName } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import Confirm from '../../lib/components/Confirm.svelte'
  import ModePicker from './ModePicker.svelte'
  import PlanTable from './PlanTable.svelte'
  import { manualMode, summarize } from './plan'

  let { initialSource }: { initialSource?: string } = $props()
  const model = getWorkspace()
  const firstSource = untrack(() => model.sources.find(s => s.id === initialSource) ?? model.sources.find(s => s.online) ?? model.sources[0])
  let sourceId = $state(firstSource?.id ?? '')
  let source = $derived(model.sources.find(s => s.id === sourceId))
  let folder = $state.raw<Directory | null>(null)
  let mode = $state<ImportMode>(manualMode(firstSource?.mode))
  let busy = $state<'folders' | 'scan' | 'start' | ''>('')
  let issue = $state('')
  let plan = $state.raw<Preview | null>(null)
  let pathParts = $derived(folder?.path.split('/').filter(Boolean) ?? [])
  let accepted = $derived(plan ? summarize(plan.items).accepted : 0)
  let confirmMove = $state(false)
  let expired = $state(false)
  let requestId = ''
  let task: AbortController | undefined
  let closed = false

  function cancel() {
    task?.abort()
    task = undefined
    busy = ''
  }

  async function browse(path: string) {
    if (!source?.online) return
    cancel()
    const { signal } = task = new AbortController()
    busy = 'folders'
    issue = ''
    try {
      const current = await model.client.folders(source.id, path, signal)
      if (!signal.aborted) folder = current
    } catch (reason) {
      if (!signal.aborted) issue = failure(reason)
    } finally {
      if (!signal.aborted) busy = ''
    }
  }

  function switchSource(id: string) {
    cancel()
    sourceId = id
    mode = manualMode(source?.mode)
    issue = ''
    folder = null
    void browse('')
  }

  async function scan() {
    if (!source || !folder || busy) return
    busy = 'scan'
    issue = ''
    expired = false
    const { signal } = task = new AbortController()
    try {
      const result = await model.client.preview({ sourceId, path: folder.path, mode }, signal)
      if (!signal.aborted) {
        requestId = crypto.randomUUID()
        plan = result
        window.scrollTo(0, 0)
      }
    } catch (reason) {
      if (!signal.aborted) issue = failure(reason)
    } finally {
      if (!signal.aborted) busy = ''
    }
  }

  async function start() {
    confirmMove = false
    if (!plan || busy || expired) return
    busy = 'start'
    issue = ''
    try {
      const batch = await model.client.start(plan.token, requestId)
      void model.refresh()
      if (!closed) location.hash = 'imports/' + batch.id
    } catch (reason) {
      expired = reason instanceof ApiError && reason.code === 'planExpired'
      issue = failure(reason)
    } finally {
      busy = ''
    }
  }

  onMount(() => { void browse('') })
  onDestroy(() => {
    closed = true
    cancel()
  })
</script>

<div class="view">
  <div class="view-head">
    <div>
      <h1>{plan ? 'План импорта' : 'Импорт'}</h1>
      {#if plan}
        <p>{source?.name}{folder?.path ? ' / ' + folder.path : ''} · {modeName[mode]}{source?.copyToS3 && mode === 'Copy' ? ' в S3' : ''}</p>
      {:else}
        <p>Проверьте состав съёмки до записи в архив.</p>
      {/if}
    </div>
    <a class="btn" href="#imports">История импорта <ArrowRight size={16}/></a>
  </div>

  {#if issue}
    <div class="notice bad problem" role="alert">
      <CircleAlert size={18} /><p>{issue}</p>
      {#if !folder && !busy}<button class="link" onclick={() => browse('')}>Повторить</button>{/if}
    </div>
  {/if}

  {#if plan}
    <div class="plan-bar between">
      <button class="btn flat" disabled={!!busy} onclick={() => { plan = null; issue = '' }}><ArrowLeft size={16} />Изменить папку</button>
      <div class="actions">
        <button class="btn" disabled={!!busy} onclick={scan}><RefreshCw class={busy === 'scan' ? 'spin' : ''} size={16} />Проверить ещё раз</button>
        <button class="btn primary" disabled={!accepted || !!busy || expired || !source?.online}
          onclick={() => mode === 'Move' ? confirmMove = true : start()}>
          {#if busy === 'start'}<LoaderCircle class="spin" size={16} />Запускаем…
          {:else}Начать импорт <ArrowRight size={16}/>{/if}
        </button>
      </div>
    </div>
    {#if mode === 'Move'}
      <div class="notice warn warning"><TriangleAlert size={18}/><p>После проверки копий файлы будут удалены из входящей папки. Для сохранения источника выберите копирование.</p></div>
    {/if}
    <PlanTable items={plan.items} {mode} />
  {:else if !model.sources.length}
    <div class="notice"><Info size={18}/>Нет доступных источников. Укажите разрешённые папки в настройках сервера.</div>
  {:else}
    <div class="import-form">
      <fieldset class="panel stack" disabled={busy === 'scan'}>
        <label class="field">Источник
          <select value={sourceId} onchange={event => switchSource(event.currentTarget.value)}>
            {#each model.sources as item (item.id)}
              <option value={item.id}>{item.name}{item.online ? '' : ' · отключён'}</option>
            {/each}
          </select>
        </label>
        {#if source?.online}
          <div class="between">
            <h2>Папка съёмки</h2>
            <button class="icon flat small" aria-label="Обновить список папок" title="Обновить список папок"
              onclick={() => browse(folder?.path ?? '')} disabled={busy === 'folders'}><RefreshCw size={16}/></button>
          </div>
          <nav aria-label="Путь источника">
            <button onclick={() => browse('')}><HardDrive size={16}/>{source.name}</button>
            {#each pathParts as part, index (pathParts.slice(0, index + 1).join('/'))}
              <ChevronRight size={14} />
              <button onclick={() => browse(pathParts.slice(0, index + 1).join('/'))}>{part}</button>
            {/each}
          </nav>
          {#if busy === 'folders'}
            <div class="loading" role="status"><LoaderCircle class="spin" size={17} />Открываем папку…</div>
          {:else if folder}
            <div class="folders">
              {#if folder.path}
                <button onclick={() => browse(pathParts.slice(0, -1).join('/'))}><ArrowLeft size={16}/> На уровень выше</button>
              {/if}
              {#each folder.folders as child (child)}
                <button onclick={() => browse([folder?.path, child].filter(Boolean).join('/'))}>
                  <Folder size={18}/><span class="wrap">{child}</span><ChevronRight size={16}/>
                </button>
              {:else}
                <p class="muted">Вложенных папок нет. Файлы появятся в плане импорта.</p>
              {/each}
            </div>
          {/if}
        {:else}
          <p class="notice warn"><CircleAlert size={18}/>Источник недоступен. Подключите носитель и обновите список.</p>
          <button class="btn" onclick={() => model.refresh()}>Обновить источники</button>
        {/if}
      </fieldset>

      <div class="panel stack settings">
        <fieldset disabled={busy === 'scan'}>
          <ModePicker {mode} allowMove={source?.allowMove ?? false} copyToS3={source?.copyToS3} onchange={selected => mode = selected}/>
        </fieldset>
        <div class="selection">
          <FolderOpen size={18} />
          <div class="wrap">
            <strong>{source?.name}{folder?.path ? ' / ' + folder.path : ''}</strong>
            <p class="quiet">Включая вложенные папки</p>
          </div>
        </div>
        {#if busy === 'scan'}
          <div class="row accent" role="status"><LoaderCircle class="spin" size={18} />Проверяем файлы и повторы…</div>
          <button class="btn" onclick={cancel}>Остановить проверку</button>
        {:else}
          <button class="btn primary" onclick={scan} disabled={!source?.online || !folder || Boolean(busy)}>
            <ScanSearch size={18}/>Показать план импорта
          </button>
        {/if}
      </div>
    </div>
  {/if}
</div>

{#if confirmMove}
  <Confirm title="Перенести файлы?" danger confirm="Перенести" onclose={() => confirmMove = false} onconfirm={start}
    description={`В плане ${files(accepted)}. После проверки всех нужных копий сервис удалит принятые файлы из входящей папки. Это действие нельзя отменить.`} />
{/if}

<style>
  .problem { margin-bottom: 18px; flex-wrap: wrap; }
  .warning { margin-top: 16px; }
  .plan-bar { padding: 14px; flex-wrap: wrap; background: var(--pane); border: 1px solid var(--stroke); border-radius: var(--radius); }
  .import-form { display: grid; gap: 20px; grid-template-columns: minmax(0, 1.5fr) minmax(290px, .9fr); max-width: 1150px; align-items: start; }
  .settings { gap: 22px; }
  h2 { font-size: 15px; }
  nav { display: flex; flex-wrap: wrap; align-items: center; gap: 6px; color: var(--quiet); margin-block: -6px 0; }
  nav button { color: var(--muted); font-size: 13px; display: inline-flex; align-items: center; gap: 8px; padding: 3px 0; min-width: 0; overflow-wrap: anywhere; }
  nav button:hover, nav button:last-child { color: var(--accent); }
  .folders { border-block: 1px solid var(--stroke); max-height: 46vh; overflow-y: auto; padding-block: 6px; scrollbar-width: thin; }
  .folders button { display: flex; align-items: center; gap: 12px; padding: 11px; width: 100%; color: var(--muted); font-size: 13px; border-radius: 8px; text-align: left; }
  .folders button:hover { background: var(--hover); }
  .folders button:focus-visible { outline-offset: -2px; }
  .folders span { color: var(--text); flex: 1; }
  .folders p { padding: 18px 0; font-size: 13px; }
  .selection { display: flex; align-items: center; gap: 12px; font-size: 13px; }
  .selection :global(svg) { color: var(--accent); }
  @media (max-width: 940px) { .import-form { grid-template-columns: 1fr; } }
  @media (max-width: 520px) {
    .plan-bar { flex-direction: column-reverse; align-items: stretch; gap: 6px; }
    .plan-bar .actions { display: grid; }
    .plan-bar .actions .btn.primary { grid-row: 1; }
  }
</style>
