<script lang="ts">
  import { onMount } from 'svelte'
  import { ArrowUpRight, ChevronLeft, ChevronRight, Film, Grid2X2, Grid3X3, ImageOff, LockKeyhole, Play, X } from '@lucide/svelte'
  import { ApiError, Client, galleryMediaUrl } from '../../lib/api/client'
  import type { Gallery } from '../../lib/api/contracts'
  import { shots } from '../../lib/format'
  import { showDialog } from '../../lib/components/dialog'

  let { link }: { link: string } = $props()
  const client = new Client(() => {})
  let gallery = $state.raw<Gallery | null>(null)
  let password = $state('')
  let loading = $state(true)
  let error = $state('')
  let dense = $state(false)
  let current = $state<number | null>(null)
  let items = $derived(gallery?.items ?? [])
  let coverIndex = $derived(Math.max(0, items.findIndex(item => item.position === gallery?.cover)))
  let active = $derived(current === null ? null : items[current])
  let failed = $state<Record<number, boolean>>({})
  let videoFailed = $state(false)
  let start: Touch | null = null

  async function load(unlock = false) {
    loading = true
    error = ''
    try {
      if (unlock) await client.unlock(link, password)
      gallery = await client.gallery(link)
      failed = {}
    } catch (e) {
      const status = e instanceof ApiError ? e.status : 0
      if (status === 404) gallery = null
      error = status === 404 ? 'Ссылка недействительна или доступ закрыт.'
        : status === 403 ? 'Не удалось войти. Проверьте пароль.'
        : status === 429 ? 'Слишком много попыток. Попробуйте через минуту.'
        : 'Не удалось открыть альбом. Проверьте подключение.'
    } finally {
      password = ''
      loading = false
    }
  }

  function show(index: number) {
    videoFailed = false
    current = (index + items.length) % items.length
  }

  function key(event: KeyboardEvent) {
    if (current === null || event.target instanceof HTMLVideoElement) return
    if (event.key === 'ArrowLeft') show(current - 1)
    if (event.key === 'ArrowRight') show(current + 1)
  }

  function swipe(event: TouchEvent) {
    if (!start || current === null || event.target instanceof HTMLVideoElement) return
    const end = event.changedTouches[0]
    const dx = end.clientX - start.clientX
    if (Math.abs(dx) > Math.max(50, Math.abs(end.clientY - start.clientY))) show(current + (dx > 0 ? -1 : 1))
    start = null
  }

  onMount(() => { void load() })
</script>

<svelte:head>
  <title>{gallery?.name ?? 'Альбом'} · Frakeeper</title>
  <meta name="robots" content="noindex,nofollow,noarchive"/>
</svelte:head>

{#snippet brand()}
  <div class="brand"><img src="/mark.svg" alt="" width="24" height="24"/>Frakeeper</div>
{/snippet}

{#snippet photo(position: number, lazy = false)}
  {#if failed[position]}
    <span class="missing"><ImageOff size={25}/>Превью недоступно</span>
  {:else}
    <img class="photo" src={galleryMediaUrl(link, position)} alt={'Кадр ' + (position + 1)}
      loading={lazy ? 'lazy' : 'eager'} decoding="async" onerror={() => failed[position] = true}/>
  {/if}
{/snippet}

{#if gallery && !gallery.locked}
  <main>
    <header class="cover">
      {#if items.length}
        <div class="backdrop">{@render photo(items[coverIndex].position)}</div>
      {/if}
      {@render brand()}
      <div class="headline">
        <h1>{gallery.name}</h1>
        {#if items.length}
          <button onclick={() => show(0)}>Смотреть альбом <ArrowUpRight size={19}/></button>
        {:else}
          <p>В этом альбоме пока нет кадров.</p>
        {/if}
      </div>
    </header>
    {#if items.length}
      <section aria-label="Галерея">
        <div class="between toolbar">
          <h2>{shots(items.length)}</h2>
          <div class="row">
            <button aria-pressed={!dense} aria-label="Крупные кадры" onclick={() => dense = false}><Grid2X2 size={19}/></button>
            <button aria-pressed={dense} aria-label="Компактная сетка" onclick={() => dense = true}><Grid3X3 size={19}/></button>
          </div>
        </div>
        <div class={['grid', dense && 'dense']}>
          {#each items as item, i (item.position)}
            <button class="tile" onclick={() => show(i)} aria-label={'Открыть кадр ' + (i + 1)}>
              {@render photo(item.position, true)}
              {#if item.video}
                <span class="video">
                  {#if item.canPlay}<Play size={14} fill="currentColor"/>{:else}<Film size={15}/>Постер{/if}
                </span>
              {/if}
            </button>
          {/each}
        </div>
      </section>
    {/if}
  </main>
{:else}
  <main class="gate">
    {@render brand()}
    <div class="prompt">
      {#if gallery?.locked}
        <LockKeyhole size={32} strokeWidth={1.5} class="accent"/>
        <h1>Закрытый альбом</h1>
        <form class="stack" onsubmit={event => { event.preventDefault(); void load(true) }}>
          <label class="field">Пароль альбома
            <input type="password" bind:value={password} required maxlength="512" autocomplete="current-password"/>
          </label>
          {#if error}<p class="bad" role="alert">{error}</p>{/if}
          <button class="btn primary" disabled={!password || loading}>Открыть альбом <ArrowUpRight size={18}/></button>
        </form>
      {:else if error}
        <h1>Альбом недоступен</h1>
        <p role="alert">{error}</p>
        <button class="link" onclick={() => load()}>Повторить</button>
      {:else}
        <p role="status">Открываем альбом…</p>
      {/if}
    </div>
  </main>
{/if}

{#if active && current !== null}
  <dialog {@attach showDialog} aria-label="Просмотр" oncancel={() => current = null} onkeydown={key}
    ontouchstart={event => start = event.touches.length === 1 ? event.touches[0] : null} ontouchend={swipe}>
    <div class="between tools">
      <span aria-live="polite">{current + 1} / {items.length}</span>
      <button onclick={() => current = null} aria-label="Закрыть просмотр"><X/></button>
    </div>
    <div class="stage">
      {#key active.position}
        {#if active.canPlay && !videoFailed}
          <!-- svelte-ignore a11y_media_has_caption (Camera clips have no separate captions.) -->
          <video controls playsinline preload="metadata" onerror={() => videoFailed = true}
            poster={galleryMediaUrl(link, active.position)} src={galleryMediaUrl(link, active.position, 'video')}></video>
        {:else}
          {@render photo(active.position)}
        {/if}
      {/key}
    </div>
    <div class="controls">
      <button aria-label="Предыдущий кадр" disabled={items.length === 1} onclick={() => show((current ?? 0) - 1)}><ChevronLeft/></button>
      <p>{videoFailed ? 'Не удалось открыть видео' : active.video && !active.canPlay ? 'Доступен только постер' : gallery?.name}</p>
      <button aria-label="Следующий кадр" disabled={items.length === 1} onclick={() => show((current ?? 0) + 1)}><ChevronRight/></button>
    </div>
  </dialog>
{/if}

<style>
  main { --pad: clamp(18px, 4vw, 74px); background: #101113; min-height: 100svh; }
  .cover { display: flex; flex-direction: column; justify-content: space-between; gap: 60px; position: relative; isolation: isolate;
    color: #fff; padding: 28px var(--pad) clamp(30px,5vw,86px); min-height: clamp(380px, 59svh, 760px); }
  .brand { display: flex; gap: 9px; align-items: center; font-size: 15px; font-weight: 780; letter-spacing: -.04em; }
  .backdrop, .backdrop::after { position: absolute; inset: 0; }
  .backdrop { z-index: -1; }
  .backdrop::after { content: ''; background: linear-gradient(180deg,#07070999,transparent 30%,#04040614 42%,#050506dc); }
  .photo { display: block; width: 100%; height: 100%; object-fit: cover; }
  .headline { display: flex; flex-wrap: wrap; align-items: flex-end; justify-content: space-between; gap: 24px; }
  h1 { font-size: clamp(38px, 6vw, 94px); font-weight: 640; line-height: 1.06; letter-spacing: -.055em; max-width: 20ch; }
  .headline button { display: flex; align-items: center; gap: 18px; background: var(--accent); color: var(--accent-text);
    padding: 14px 21px; border-radius: 30px; font-weight: 760; }
  section { padding: 0 var(--pad) var(--pad); }
  .toolbar { padding: clamp(18px, 2.4vw, 36px) 0; }
  .toolbar button, dialog button { display: grid; place-items: center; width: 40px; height: 40px; border-radius: 50%; color: var(--muted); }
  .toolbar button[aria-pressed=true], .toolbar button:hover, dialog button { background: #ffffff19; color: white; }
  h2 { font-size: 17px; font-weight: 650; }
  .grid { display: grid; grid-template-columns: repeat(3,minmax(0,1fr)); gap: clamp(6px,1vw,18px); }
  .dense { grid-template-columns: repeat(5,minmax(0,1fr)); }
  .tile { display: block; position: relative; aspect-ratio: 1.42; overflow: hidden; border-radius: 5px; background: var(--pane); }
  .dense .tile { aspect-ratio: 1; }
  .tile .photo { position: absolute; inset: 0; }
  .video { background: #080808bb; padding: 7px 10px; font-size: 12px; color: white; border-radius: 22px;
    display: flex; align-items: center; gap: 6px; position: absolute; right: 10px; bottom: 10px; }
  .missing { display: grid; height: 100%; align-content: center; justify-items: center; gap: 10px; font-size: 12px; color: var(--muted); }
  .gate { display: grid; padding: 28px var(--pad); grid-template-rows: auto 1fr; background: radial-gradient(ellipse at 50% 20%, #212627, #101113 70%); }
  .prompt { display: grid; gap: 26px; width: min(100%, 360px); place-self: center; padding-bottom: 8vh; }
  .prompt h1 { font-size: clamp(25px, 6vw, 35px); }
  .prompt input, .prompt .btn { min-height: 48px; font-size: 16px; }
  dialog { color: #fff; background: #08090a; border: 0; padding: 0; margin: 0; width: 100%; max-width: none; height: 100dvh;
    max-height: none; display: grid; grid-template-rows: auto minmax(0,1fr) auto; }
  .tools, .controls { padding: 12px 24px; font-size: 13px; }
  .controls { display: grid; align-items: center; text-align: center; grid-template-columns: auto 1fr auto; gap: 10px; }
  .controls p { overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
  .stage { min-height: 0; }
  .stage .photo, video { width: 100%; height: 100%; object-fit: contain; }
  @media (max-width: 760px) {
    .grid { grid-template-columns: repeat(2,minmax(0,1fr)); }
    .dense { grid-template-columns: repeat(3,minmax(0,1fr)); }
    .tile { aspect-ratio: 1; }
    .cover { min-height: 52svh; }
    .controls, .tools { padding-inline: 16px; }
  }
  @media (prefers-reduced-motion: no-preference) and (hover:hover) {
    .tile .photo { transition: transform .3s ease; }
    .tile:hover .photo { transform: scale(1.035); }
  }
</style>
