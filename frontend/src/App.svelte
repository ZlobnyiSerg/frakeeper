<script lang="ts">
  import { checkHealth } from './lib/api/health'

  let pending = $state.raw(checkHealth())
</script>

<main>
  <section aria-labelledby="name">
    <svg viewBox="0 0 64 48" width="64" height="48" aria-hidden="true">
      <path d="M17 3H3v12m44-12h14v12M3 33v12h14m44-12v12H47" />
      <circle cx="32" cy="24" r="13"/>
      <path d="m26 24 4 4 8-8"/>
    </svg>
    <h1 id="name">Frakeeper</h1>
    <p>Self-hosted photo library</p>
    <div role="status">
      {#await pending}
        Checking API…
      {:then online}
        {#if online}
          <span class="ready">API connected</span>
        {:else}
          API unavailable
          <button onclick={() => pending = checkHealth()}>Retry</button>
        {/if}
      {/await}
    </div>
  </section>
</main>

<style>
  main {
    min-height: 100svh;
    display: grid;
    place-items: center;
    background: #111514;
    color: #f3f5ef;
    text-align: center;
    font: 1rem/1.5 system-ui, sans-serif;
  }
  svg { fill: none; stroke: #c3ec94; stroke-width: 3; stroke-linejoin: round; }
  h1 { margin: .25em 0 0; font-size: clamp(2.5rem, 9vw, 4rem); letter-spacing: -.06em; }
  p { color: #b0bcb6; margin: 0 0 2rem; }
  [role="status"] { font: .9rem monospace; color: #ffce9b; }
  .ready { color: #c3ec94; }
  button { margin-left: .5rem; border: 0; border-radius: .3rem; padding: .5rem 1rem; cursor: pointer; }
</style>
