<script lang="ts">
  import { onMount, tick, untrack } from 'svelte'
  import {
    Activity, Album, Archive, ArrowUpRight, CheckCircle, CircleAlert, Ellipsis,
    FolderOpen, Images, Import, Layers, ListChecks, LoaderCircle, LogOut, Plus, Server, X
  } from '@lucide/svelte'
  import type { Client } from '../lib/api/client'
  import { setWorkspace, WorkspaceModel } from '../lib/workspace.svelte'
  import { route, type Section } from '../lib/routes'
  import { number, shots } from '../lib/format'
  import Brand from '../lib/components/Brand.svelte'
  import Modal from '../lib/components/Modal.svelte'
  import Library from './library/Library.svelte'
  import Albums from './albums/Albums.svelte'
  import ImportPage from './import/ImportPage.svelte'
  import History from './import/History.svelte'
  import Sources from './sources/Sources.svelte'
  import Overview from './overview/Overview.svelte'

  let { client, logout }: { client: Client; logout: () => Promise<void> } = $props()
  const model = setWorkspace(new WorkspaceModel(untrack(() => client)))
  const links = [
    { id: 'library', icon: Images, name: 'Все кадры' },
    { id: 'series', icon: Layers, name: 'Серии' },
    { id: 'review', icon: ListChecks, name: 'На проверку' },
    { id: 'albums', icon: Album, name: 'Альбомы' },
    { id: 'imports', icon: Archive, name: 'История импорта' },
    { id: 'sources', icon: FolderOpen, name: 'Источники' },
    { id: 'overview', icon: Activity, name: 'Сводка' }
  ] as const
  let hash = $state(location.hash)
  let current = $derived(route(hash))
  const focusMain = () => document.getElementById('content')?.focus({ preventScroll: true })
  let showMenu = $state(false)
  let leaving = $state(false)
  let currentBatch = $derived(model.active[0])
  let progress = $derived(currentBatch?.total ? Math.round(currentBatch.done / currentBatch.total * 100) : 0)

  async function change() {
    hash = location.hash
    showMenu = false
    await tick()
    window.scrollTo(0, 0)
    focusMain()
  }

  async function signOut() {
    if (leaving) return
    leaving = true
    try {
      await logout()
    } catch (reason) {
      showMenu = false
      model.report(reason)
    } finally {
      leaving = false
    }
  }

  function active(name: Section) {
    return current.section === name ? 'page' : undefined
  }

  onMount(() => model.start())
</script>

<svelte:window onhashchange={change} />
<a class="skip" href="#content" onclick={(event) => { event.preventDefault(); focusMain() }}>К содержанию</a>

{#snippet navigation()}
  <nav aria-label="Разделы архива">
    {#each links as item (item.id)}
      {#if item.id === 'imports'}<div class="rule"></div>{/if}
      <a href={'#' + item.id} aria-current={active(item.id)} title={item.name} onclick={() => showMenu = false}>
        <item.icon size={18} strokeWidth={1.8} /><span>{item.name}</span>
        {#if item.id === 'library' && model.stats?.captures}
          <small>{number(model.stats.captures)}</small>
        {:else if item.id === 'series' && model.stats?.groups}
          <small>{number(model.stats.groups)}</small>
        {:else if item.id === 'imports' && model.active.length}
          <LoaderCircle size={14} class="spin accent" />
        {/if}
      </a>
    {/each}
  </nav>
{/snippet}

{#snippet account()}
  <div class="account">
    <Server size={18} />
    <div>
      <strong>Локальный архив</strong>
      <span>{model.problem ? 'Нет связи' : model.stats ? shots(model.stats.captures) : 'Подключение…'}</span>
    </div>
    <button class="icon flat small" onclick={signOut} aria-label="Выйти из архива" title="Выйти из архива" disabled={leaving}>
      <LogOut size={17} />
    </button>
  </div>
{/snippet}

<div class="shell">
  <aside class="rail">
    <a class="brand-link" href="#library"><Brand /></a>
    <a class="btn primary add" href="#import" aria-current={active('import')}><Import size={18}/>Импортировать</a>
    {@render navigation()}
    <div class="bottom">
      {#if currentBatch}
        <a class="activity" href={'#imports/' + currentBatch.id}>
          <div class="between"><strong>Импорт #{currentBatch.id}</strong><span>{progress}%</span></div>
          <progress value={progress} max="100" aria-label="Выполнено"></progress>
        </a>
      {/if}
      {@render account()}
    </div>
  </aside>

  <header class="mobile">
    <a href="#library"><Brand size={30} /></a>
    {#if currentBatch}
      <a class="link" href={'#imports/' + currentBatch.id}><LoaderCircle size={15} class="spin" />Импорт {progress}%</a>
    {/if}
  </header>
  <nav class="tabs mobile" aria-label="Вкладки">
    <a href="#library" aria-current={active('library')}><Images size={21} />Кадры</a>
    <a href="#series" aria-current={active('series')}><Layers size={21} />Серии</a>
    <a class="new" href="#import" aria-label="Импортировать" aria-current={active('import')}><Plus size={24} /></a>
    <a href="#albums" aria-current={active('albums')}><Album size={21} />Альбомы</a>
    <button onclick={() => showMenu = true} aria-expanded={showMenu}><Ellipsis size={21} />Ещё</button>
  </nav>

  <main id="content" tabindex="-1">
    {#if model.problem}
      <div class="notice bad problem" role="alert">
        <CircleAlert size={18} />
        <p>{model.problem}</p>
        <button class="link" onclick={() => model.refresh()}>Повторить</button>
      </div>
    {/if}
    {#if !model.ready}
      <p class="loading" role="status"><LoaderCircle size={17} class="spin" />Загружаем архив…</p>
    {:else if model.stats}
      {#key hash}
        {#if current.section === 'import'}
          <ImportPage initialSource={current.sourceId} />
        {:else if current.section === 'imports'}
          <History batchId={current.id} />
        {:else if current.section === 'sources'}
          <Sources />
        {:else if current.section === 'overview'}
          <Overview />
        {:else if current.section === 'albums'}
          <Albums albumId={current.id} />
        {:else}
          <Library series={current.section === 'series'} review={current.section === 'review'}
            batchId={current.section === 'library' ? current.id : undefined} />
        {/if}
      {/key}
    {/if}
  </main>
  {#if showMenu}
    <Modal title="Разделы" onclose={() => showMenu = false}>
      {@render navigation()}
      {@render account()}
    </Modal>
  {/if}
  {#if model.message}
    {const note = $derived(model.message)}
    <div class={['toast', note.error && 'bad']} role={note.error ? 'alert' : 'status'}>
      {#if note.error}<CircleAlert size={18} />{:else}<CheckCircle class="accent" size={18} />{/if}
      <span>{note.text}</span>
      {#if note.target}
        <a class="link" href={note.target} onclick={() => model.message = null}>{note.label}<ArrowUpRight size={14} /></a>
      {/if}
      <button class="icon flat small" aria-label="Скрыть сообщение" onclick={() => model.message = null}><X size={15} /></button>
    </div>
  {/if}
</div>

<style>
  .shell { --nav-width: 230px; --dock: 0px; }
  .skip { position: fixed; top: -100px; left: 10px; padding: 8px; background: var(--pane); z-index: 20; }
  .skip:focus { top: 10px; }
  .rail {
    position: fixed; top: 0; bottom: 0; left: 0; z-index: 3;
    width: var(--nav-width); min-height: 0; overflow-y: auto;
    display: flex; flex-direction: column; padding: 28px 17px 18px;
    background: var(--rail); border-right: 1px solid #ffffff0f;
  }
  .brand-link { display: flex; align-items: center; padding-inline: 8px; }
  .add { margin: 32px 3px 25px; padding-block: 12px; }
  nav { display: grid; gap: 4px; }
  nav a, nav button { display: flex; align-items: center; gap: 12px; min-height: 42px; padding-inline: 12px; font-size: 13px; font-weight: 640; color: var(--muted); border-radius: 9px; transition: background .16s, color .16s; }
  nav a:hover, nav button:hover { color: var(--text); background: #ffffff08; }
  nav a[aria-current] { color: var(--accent); background: var(--accent-wash); }
  nav a span { flex: 1; }
  nav small { font-size: 12px; opacity: .8; }
  .rule { margin: 15px 11px; height: 1px; background: var(--stroke); }
  .bottom { margin-top: auto; padding-top: 40px; }
  .activity { display: grid; gap: 10px; padding: 14px; border-radius: 10px; background: var(--raised); font-size: 12px; }
  .activity:hover { background: var(--hover); }
  .activity span { color: var(--accent); }
  .account { display: flex; align-items: center; gap: 9px; border-top: 1px solid var(--stroke); padding: 19px 2px 0 9px; margin-top: 21px; color: var(--muted); }
  .account div { flex: 1; display: grid; gap: 2px; font-size: 11px; }
  .account strong { font-size: 12px; color: var(--text); }
  .problem { margin: 20px var(--gutter) 0; }
  .problem p { flex: 1; }
  main { margin-left: var(--nav-width); padding-bottom: var(--dock); min-height: 100svh; outline: 0; }
  .mobile { display: none; }
  .toast {
    display: flex; align-items: center; gap: 11px; z-index: 10; position: fixed;
    bottom: calc(20px + var(--dock)); right: 20px; max-width: min(94vw, 460px);
    padding: 12px 12px 12px 18px; border: 1px solid var(--strong); border-radius: 13px;
    font-size: 13px; background: var(--raised); box-shadow: 0 8px 48px #0007;
  }
  .toast span { flex: 1; }
  @media (max-width: 1080px) and (min-width: 861px) {
    .shell { --nav-width: 208px; }
    .rail { padding-inline: 10px; }
  }
  @media (max-width: 860px) {
    .shell { --nav-width: 0px; --dock: calc(66px + env(safe-area-inset-bottom)); }
    .rail { display: none; }
    header.mobile { display: flex; align-items: center; justify-content: space-between; padding: 12px var(--gutter); border-bottom: 1px solid var(--stroke); }
    header a { display: inline-flex; }
    nav.tabs {
      display: grid; align-items: center; grid-template-columns: repeat(5, 1fr);
      position: fixed; bottom: 0; left: 0; right: 0; z-index: 4; height: var(--dock);
      background: var(--rail); box-shadow: 0 -3px 20px #0003; border-top: 1px solid var(--stroke);
      padding: 6px 6px calc(6px + env(safe-area-inset-bottom));
    }
    nav.tabs a, nav.tabs button { flex-direction: column; justify-content: center; font-size: 10px; padding: 3px 0; gap: 3px; background: none; }
    nav.tabs .new { justify-self: center; border-radius: 14px; width: 46px; height: 42px; background: var(--accent); color: var(--accent-text); }
    .toast { right: 3vw; }
  }
</style>
