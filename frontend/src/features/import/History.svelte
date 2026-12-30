<script lang="ts">
  import { onMount } from 'svelte'
  import {
    Archive, ArrowLeft, ArrowRight, CheckCircle, ChevronRight, CircleAlert,
    Clock, Import, LoaderCircle, RefreshCw, TriangleAlert
  } from '@lucide/svelte'
  import type { Batch } from '../../lib/api/contracts'
  import { batchActive, batchName, failure, label, modeName, number, percent, timestamp } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'

  let { batchId }: { batchId?: number } = $props()
  const model = getWorkspace()
  let detail = $state.raw<Batch | null>(null)
  let busy = $state(false)
  let error = $state('')
  let sequence = 0

  async function sync() {
    if (!batchId) return
    const n = ++sequence
    try {
      const response = await model.client.batch(batchId)
      if (n !== sequence) return
      detail = response
      error = ''
    } catch (reason) {
      if (n === sequence) error = failure(reason)
    }
  }

  async function retry(id: number) {
    busy = true
    try {
      const batch = await model.client.retry(id)
      model.notify('Повторная обработка запущена')
      if (batchId === batch.id) await sync()
      else location.hash = 'imports/' + batch.id
      void model.refresh()
    } catch (reason) {
      model.report(reason)
    } finally {
      busy = false
    }
  }

  onMount(() => {
    void sync()
    return model.onRefresh(sync)
  })
</script>

{#snippet state(batch: Batch)}
  <span class={['pill', batch.state === 'Failed' || batch.failed ? 'bad' : batchActive(batch) ? 'warn' : 'accent']}>
    {#if batch.state === 'Failed' || batch.failed}<CircleAlert size={14} />
    {:else if batch.state === 'Running'}<LoaderCircle class="spin" size={14}/>
    {:else if batch.state === 'Queued'}<Clock size={14} />
    {:else}<CheckCircle size={14}/>{/if}
    {batchName[batch.state]}
  </span>
{/snippet}

<div class="view">
  {#if batchId}
    <a class="link back" href="#imports"><ArrowLeft size={15}/>История импорта</a>
    <div class="view-head">
      <div>
        <h1>Импорт #{batchId}</h1>
        {#if detail}
          <p>{model.sourceName(detail.sourceId)}{detail.path ? ' / ' + detail.path : ''} · {modeName[detail.mode]} · {timestamp(detail.createdAt)}</p>
        {/if}
      </div>
      {#if detail && detail.done > 0}
        <a class="btn primary" href={'#library/' + detail.id}>Показать кадры <ArrowRight size={16}/></a>
      {/if}
    </div>
    {#if error}
      <div class="notice bad" role="alert"><CircleAlert size={17}/>{error}<button class="link" onclick={sync}>Обновить</button></div>
    {/if}
    {#if detail}
      {const batch = $derived(detail)}
      <div class="stack data">
        <div class="panel stack">
          <div class="between">
            {@render state(batch)}
            <p class="muted">{number(batch.done)} из {number(batch.total)} · {percent(batch.done, batch.total)}%</p>
          </div>
          <progress aria-label="Обработано" value={batch.done} max={Math.max(batch.total, 1)}></progress>
          <dl>
            <div><dt>Добавлено файлов</dt><dd>{number(batch.added)}</dd></div>
            <div><dt>Кадров</dt><dd>{number(batch.captures)}</dd></div>
            <div><dt>Повторов</dt><dd>{number(batch.duplicates)}</dd></div>
            <div><dt>Пропущено</dt><dd>{number(batch.skipped)}</dd></div>
            <div><dt>Ошибок</dt><dd class={batch.failed ? 'bad' : ''}>{number(batch.failed)}</dd></div>
          </dl>
          {#if batchActive(batch)}
            <p class="muted">Можно закрыть страницу. Сервер продолжит импорт.</p>
          {:else if batch.state === 'Failed' || batch.failed}
            <div><button class="btn" disabled={busy} onclick={() => retry(batch.id)}><RefreshCw size={16} class={busy ? 'spin' : ''}/>Повторить обработку</button></div>
          {:else}
            <div class="actions"><a href="#import" class="btn"><Import size={16}/>Следующий импорт</a></div>
          {/if}
        </div>
        {#if batch.issues.length}
          <section class="panel">
            <h2 class="row"><TriangleAlert class="warn" size={18}/>Требуют внимания</h2>
            {#each batch.issues as issue, i (issue.path + ':' + issue.code + ':' + i)}
              <div class="between problem"><span class="wrap">{issue.path}</span><span class="warn">{label(issue.code)}</span></div>
            {/each}
          </section>
        {/if}
      </div>
    {:else if !error}
      <p role="status" class="loading"><LoaderCircle class="spin" size={18}/>Загружаем отчёт…</p>
    {/if}
  {:else}
    <div class="view-head">
      <h1>История импорта</h1>
      <a href="#import" class="btn"><Import size={15} />Новый импорт</a>
    </div>
    <div class="data">
      {#each model.batches as batch (batch.id)}
        <a class="entry" href={'#imports/' + batch.id}>
          <div class="wrap">
            <strong>#{batch.id} · {model.sourceName(batch.sourceId)}{batch.path ? ' / ' + batch.path : ''}</strong>
            <p class="quiet">{timestamp(batch.createdAt)} · {modeName[batch.mode]}</p>
          </div>
          <div class="totals">
            {number(batch.done)} / {number(batch.total)}
            {#if batchActive(batch)}<progress aria-label="Обработано" value={batch.done} max={Math.max(batch.total, 1)}></progress>{/if}
          </div>
          <div>{@render state(batch)}</div>
          <ChevronRight class="muted" size={16}/>
        </a>
      {:else}
        <div class="empty">
          <Archive size={34} class="muted"/>
          <h2>Пока нет импортов</h2>
          <p class="muted">Здесь появятся отчёты о загрузке файлов.</p>
          <a class="btn primary" href="#import">Выбрать папку <ArrowRight size={16}/></a>
        </div>
      {/each}
    </div>
  {/if}
</div>

<style>
  .data { max-width: 1050px; }
  .back { margin-bottom: 14px; }
  .pill { font-size: 12px; white-space: nowrap; }
  .panel { font-size: 13px; }
  dl { display: grid; grid-template-columns: repeat(auto-fit, minmax(110px, 1fr)); gap: 20px; margin-block: 6px 12px; }
  dt { color: var(--muted); font-size: 12px; }
  dd { font-size: 26px; font-weight: 710; margin-top: 4px; }
  .entry { display: grid; grid-template-columns: minmax(0, 1fr) minmax(92px, .27fr) 120px 24px; align-items: center; gap: 20px; padding: 18px; font-size: 13px; border: 1px solid var(--stroke); border-radius: 12px; background: var(--pane); }
  .entry + .entry { margin-top: 9px; }
  .entry:hover { border-color: var(--strong); background: var(--raised); }
  .totals { display: grid; gap: 4px; font-size: 12px; color: var(--muted); }
  .problem { border-top: 1px solid var(--stroke); padding-top: 12px; margin-top: 12px; }
  .problem .warn { text-align: right; min-width: 35%; }
  .empty { display: grid; justify-items: center; gap: 12px; text-align: center; padding: 16vh 0; }
  .empty .btn { margin-top: 12px; }
  @media (max-width: 650px) {
    .entry { grid-template-columns: minmax(0, 1fr) auto; gap: 10px; }
    .entry > :global(svg) { display: none; }
    .totals { grid-row: 2; grid-column: 1 / -1; }
  }
</style>
