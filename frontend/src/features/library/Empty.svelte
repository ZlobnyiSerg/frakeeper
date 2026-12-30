<script lang="ts">
  import { ArrowRight, Import } from '@lucide/svelte'
  import { getWorkspace } from '../../lib/workspace.svelte'

  const model = getWorkspace()
</script>

<div class="empty">
  <svg viewBox="0 0 280 178" width="246" aria-hidden="true">
    <defs>
      <linearGradient id="frame" x1="0" x2="0" y1="0" y2="1">
        <stop stop-color="#484d50"/><stop offset="1" stop-color="#282c2f"/>
      </linearGradient>
      <linearGradient id="dusk" x1="0" x2="0" y1="0" y2="1">
        <stop stop-color="#334654"/><stop offset=".68" stop-color="#ffa974"/><stop offset="1" stop-color="#91665c"/>
      </linearGradient>
      <linearGradient id="valley" x1="0" x2="0" y1="0" y2="1">
        <stop stop-color="#608f90"/><stop offset=".68" stop-color="#f8dfa7"/><stop offset="1" stop-color="#ba9876"/>
      </linearGradient>
      <linearGradient id="hill" x1="0" x2="0" y1="0" y2="1">
        <stop stop-color="#57766a"/><stop offset="1" stop-color="#334947"/>
      </linearGradient>
    </defs>
    <g transform="rotate(-16 146 129)">
      <rect x="28" y="46" width="108" height="101" rx="7" stroke="#525961" fill="#262b30"/>
      <rect x="36" y="54" width="92" height="78" rx="3" fill="url(#dusk)"/>
      <path d="M36 100l21-18 25 20 24-9 22 17v22H36Z" fill="#655c5f"/>
      <path d="M36 113l43-10 49 24v5H36Z" fill="#293d43"/>
    </g>
    <g transform="rotate(15 146 129)">
      <rect x="144" y="46" width="108" height="101" rx="7" stroke="#525961" fill="#262b30"/>
      <rect x="152" y="54" width="92" height="78" rx="3" fill="#61778b"/>
      <path d="M152 116l42-4 30-45 20 25v40h-92Z" fill="#314452"/>
      <path d="M214 82l10-15 11 14-8-3-7 14 2-11Z" fill="#a2afbb"/>
    </g>
    <g transform="rotate(-3 140 94)">
      <rect x="67" y="33" width="146" height="119" rx="9" stroke="#70787d" fill="url(#frame)"/>
      <rect x="76" y="42" width="128" height="90" rx="4" fill="url(#valley)"/>
      <circle cx="150" cy="79" r="13" fill="#fff1bc"/>
      <path d="M76 85l28-18 22 26 19-4 19 8 24-27 16 15v47H76Z" fill="#798b7b"/>
      <path d="M76 87l43 18 42-9 43 14v22H76Z" fill="url(#hill)"/>
      <path d="M76 116l46-13 22 9 23-5 37-23v48H76Z" fill="#1e3838"/>
      <path d="M145 112l-20 8 23 3-37 9h43l9-10-25-3Z" fill="#8cae9c"/>
      <path d="M86 57v-6h8m92 0h8v6m0 60v6h-8m-92 0h-8v-6" fill="none" stroke="#fff9" stroke-width="1.5"/>
    </g>
  </svg>
  <h2>Добавьте первую съёмку</h2>
  <p>Выберите папку с фотографиями. Frakeeper покажет будущие пути и найдёт точные повторы.</p>
  {#if model.sources.length}
    <a class="btn primary" href="#import"><Import size={18}/>Импортировать</a>
  {:else}
    <a class="btn primary" href="#sources">Источники <ArrowRight size={17}/></a>
  {/if}
</div>

<style>
  .empty { display: flex; flex-direction: column; align-items: center; justify-content: center; min-height: calc(100svh - 270px); padding: 28px 0; text-align: center; }
  h2 { font-size: clamp(22px, 2.2vw, 29px); letter-spacing: -.04em; margin: 22px 0 10px; }
  p { color: var(--muted); line-height: 1.7; max-width: 400px; margin-bottom: 24px; }
  a { padding: 12px 21px; }
</style>
