<script lang="ts">
  import {
    ArrowRight, CircleAlert, HardDrive, Import, Info, LoaderCircle, Radio, RefreshCw, SlidersHorizontal
  } from '@lucide/svelte'
  import type { ImportMode, Source } from '../../lib/api/contracts'
  import { failure, label, modeName, timestamp } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'
  import Modal from '../../lib/components/Modal.svelte'
  import ModePicker from '../import/ModePicker.svelte'

  const model = getWorkspace()
  let editing = $state.raw<Source | null>(null)
  let mode = $state<ImportMode>('Copy')
  let enabled = $state(false)
  let confirmed = $state(false)
  let saving = $state(false)
  let error = $state('')
  let refresh = $state(false)

  async function reload() {
    refresh = true
    try { await model.refresh() } finally { refresh = false }
  }

  function edit(source: Source) {
    editing = source
    mode = source.mode
    enabled = source.watching
    confirmed = false
    error = ''
  }

  async function save() {
    if (!editing || saving || (enabled && mode === 'Move' && !confirmed)) return
    saving = true
    try {
      const updated = await model.client.watch(editing, enabled, mode)
      model.sources = model.sources.map(s => s.id === updated.id ? updated : s)
      editing = null
      model.notify(updated.watching ? 'Наблюдение включено' : 'Настройки источника сохранены')
      void model.refresh()
    } catch (reason) {
      error = failure(reason)
    } finally {
      saving = false
    }
  }
</script>

<div class="view">
  <div class="view-head">
    <div><h1>Источники</h1><p>Автоматический импорт из разрешённых папок.</p></div>
    <button class="btn" onclick={reload} disabled={refresh}><RefreshCw size={16} class={refresh ? 'spin' : ''}/>Обновить</button>
  </div>
  <div class="stack sources">
    {#each model.sources as source (source.id)}
      <section class="panel stack">
        <div class="between">
          <div class="row wrap">
            <span class="drive"><HardDrive size={19}/></span>
            <h2>{source.name}</h2>
          </div>
          <span class={['pill', source.online ? 'accent' : 'warn']}><i></i>{source.online ? 'В сети' : 'Отключён'}</span>
        </div>
        <dl>
          <div>
            <dt>Наблюдение</dt>
            <dd>{#if source.watching}<Radio size={16} class="accent"/>Включено{:else}Выключено{/if}</dd>
          </div>
          <div><dt>Режим</dt><dd>{modeName[source.mode]}{source.copyToS3 && source.mode === 'Copy' ? ' в S3' : ''}</dd></div>
          <div><dt>Последняя проверка</dt><dd>{timestamp(source.lastScanAt)}</dd></div>
        </dl>
        {#if source.issue}
          <div class="notice warn"><CircleAlert size={18}/>{label(source.issue)}</div>
        {/if}
        <div class="actions">
          <button class="btn" onclick={() => edit(source)}><SlidersHorizontal size={16}/>Настроить</button>
          {#if source.online}<a class="btn flat" href={'#import/' + encodeURIComponent(source.id)}><Import size={16}/>Импортировать</a>{/if}
        </div>
      </section>
    {:else}
      <p class="notice"><Info size={18}/>В конфигурации сервера пока нет папок. Добавьте источник и перезапустите Frakeeper.</p>
    {/each}
    <a class="link" href="#imports">История импорта <ArrowRight size={16}/></a>
  </div>
</div>

{#if editing}
  <Modal title={editing.name} onclose={() => editing = null} blockClose={saving}>
    <div class="stack">
      <fieldset disabled={saving} class="stack">
        <label class="row toggle">
          <input type="checkbox" bind:checked={enabled} onchange={() => confirmed = false}/>
          <strong>Наблюдать за всей папкой</strong>
        </label>
        <p class="muted hint">В архив попадут готовые файлы из корня и вложенных папок. При разовом импорте режим можно выбрать заново.</p>
        <ModePicker {mode} allowMove={editing.allowMove} copyToS3={editing.copyToS3} onchange={value => { mode = value; confirmed = false }}/>
        {#if enabled && mode === 'Move'}
          <label class="notice warn">
            <input type="checkbox" bind:checked={confirmed}/>
            Разрешаю удалять принятые файлы из входящей папки после проверки всех нужных копий.
          </label>
        {/if}
      </fieldset>
      {#if error}<p class="bad" role="alert">{error}</p>{/if}
      <button class="btn primary" onclick={save} disabled={saving || (mode === 'Move' && enabled && !confirmed)}>
        {#if saving}<LoaderCircle size={16} class="spin"/>{/if}Сохранить
      </button>
    </div>
  </Modal>
{/if}

<style>
  .sources { max-width: 860px; }
  .drive { display: grid; place-items: center; border-radius: 11px; color: var(--muted); width: 40px; height: 40px; background: var(--hover); flex: none; }
  .between .row { gap: 12px; }
  .pill { font-size: 11px; flex-shrink: 0; }
  .pill i { display: block; width: 6px; height: 6px; background: currentColor; border-radius: 50%; }
  dl { display: grid; grid-template-columns: repeat(3, 1fr); gap: 16px; padding-block: 15px; border-block: 1px solid var(--stroke); }
  dt { color: var(--muted); font-size: 12px; }
  dd { margin-top: 5px; font-size: 13px; font-weight: 680; display: flex; align-items: center; gap: 7px; }
  .sources > .link { margin: 8px 0; justify-self: start; }
  .toggle { cursor: pointer; }
  .hint { margin-top: -6px; font-size: 13px; }
  @media (max-width: 560px) {
    dl { display: flex; flex-wrap: wrap; column-gap: 22px; }
    .drive { display: none; }
  }
</style>
