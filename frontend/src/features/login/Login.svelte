<script lang="ts">
  import { ArrowRight, Eye, EyeOff, KeyRound, LoaderCircle, LockKeyhole, RefreshCw } from '@lucide/svelte'
  import type { Session } from '../../lib/api/contracts'
  import { ApiError, type Client } from '../../lib/api/client'
  import { failure } from '../../lib/format'
  import Brand from '../../lib/components/Brand.svelte'
  import Landscape from './Landscape.svelte'

  interface Props {
    client: Client
    session: Session | null
    checking: boolean
    expired: boolean
    retry: () => void
    onsuccess: (session: Session) => void
  }
  let { client, session, checking, expired, retry, onsuccess }: Props = $props()
  let password = $state('')
  let reveal = $state(false)
  let sending = $state(false)
  let error = $state('')

  async function submit(event: SubmitEvent & { currentTarget: HTMLFormElement }) {
    event.preventDefault()
    if (!session || sending || !password) return
    error = ''
    const field = event.currentTarget.elements.namedItem('password')
    sending = true
    try {
      const current = await client.session(password)
      password = ''
      if (current.authenticated) onsuccess(current)
      else error = 'Проверьте пароль и попробуйте ещё раз.'
    } catch (reason) {
      if (reason instanceof ApiError && reason.status === 401) {
        error = 'Неверный пароль. Проверьте раскладку и попробуйте снова.'
        if (field instanceof HTMLInputElement) field.select()
      } else {
        error = failure(reason)
      }
    } finally {
      sending = false
    }
  }
</script>

<main class="login">
  <Landscape />
  <section aria-labelledby="login-title">
    <div class="content">
      <Brand size={40} />
      <h1 id="login-title">Вход в архив</h1>
      {#if checking}
        <p class="row muted" role="status"><LoaderCircle size={16} class="spin" /> Проверяем подключение…</p>
      {:else if !session}
        <div class="stack">
          <p role="alert" class="bad">Сервис недоступен. Убедитесь, что Frakeeper запущен.</p>
          <button class="btn" onclick={retry}><RefreshCw size={16} /> Подключиться снова</button>
        </div>
      {:else}
        <form onsubmit={submit}>
          {#if expired}<p class="warn expired" role="status">Сеанс завершён. Войдите снова.</p>{/if}
          <label for="password">Пароль владельца</label>
          <div class="password">
            <LockKeyhole size={18} />
            <input id="password" name="password" type={reveal ? 'text' : 'password'}
              bind:value={password} autocomplete="current-password"
              aria-invalid={Boolean(error)} aria-describedby={error ? 'login-error' : undefined}
              placeholder="Введите пароль" required />
            <button type="button" class="icon flat" aria-label={reveal ? 'Скрыть пароль' : 'Показать пароль'}
              onclick={() => reveal = !reveal}>
              {#if reveal}<EyeOff size={18}/>{:else}<Eye size={18}/>{/if}
            </button>
          </div>
          {#if error}<p id="login-error" class="bad" role="alert">{error}</p>{/if}
          <button type="submit" class="btn primary submit" disabled={sending}>
            {#if sending}<LoaderCircle class="spin" size={18} /> Входим…
            {:else}Открыть архив <ArrowRight size={18} />{/if}
          </button>
          {#if session.generatedPassword}
            <p class="hint"><KeyRound size={16} /><span>Пароль для входа находится в файле <code>state/owner-password.txt</code> на сервере.</span></p>
          {/if}
        </form>
      {/if}
    </div>
    {#if session}<div class="local"><i></i>Локальный сервер</div>{/if}
  </section>
</main>

<style>
  .login { display: grid; grid-template-columns: minmax(0, 1.16fr) minmax(424px, 1fr); min-height: 100svh; padding: 20px; }
  section { position: relative; display: grid; place-items: center; padding: 90px clamp(36px, 5vw, 100px); }
  .content { width: min(100%, 368px); }
  h1 { font-size: clamp(30px, 2.6vw, 38px); margin-block: 51px 31px; }
  label { display: block; font-size: 13px; font-weight: 670; margin-bottom: 9px; }
  .expired { margin-bottom: 14px; }
  .password { position: relative; color: var(--muted); }
  .password :global(> svg), .password button { position: absolute; top: 50%; transform: translateY(-50%); }
  .password :global(> svg) { left: 16px; pointer-events: none; }
  .password input:not([type="checkbox"]) { padding-inline: 46px; color: var(--text); background: var(--pane); height: 50px; border-radius: 11px; border-color: var(--strong); width: 100%; }
  .password input:not([type="checkbox"]):focus { border-color: var(--accent); }
  .password input[aria-invalid="true"]:not([type="checkbox"]) { border-color: var(--danger); }
  .password button { right: 6px; }
  .bad { font-size: 13px; margin-top: 8px; }
  .submit { min-height: 50px; width: 100%; border-radius: 11px; margin-top: 20px; font-size: 15px; }
  .hint { margin-top: 24px; display: flex; align-items: flex-start; gap: 10px; font-size: 13px; color: var(--muted); line-height: 1.65; }
  .hint :global(svg) { margin-top: 3px; }
  .hint code { color: #c3cdd5; display: inline-block; max-width: 100%; }
  .local { position: absolute; bottom: 20px; display: flex; align-items: center; gap: 9px; font-size: 12px; color: var(--muted); }
  .local i { width: 6px; height: 6px; border-radius: 50%; background: var(--accent); box-shadow: 0 0 0 4px var(--accent-wash); }
  @media (max-width: 760px) {
    .login { display: grid; grid-template-columns: 100%; grid-template-rows: clamp(144px, 31svh, 380px) 1fr; padding: 12px; }
    section { padding: 32px 16px 70px; }
    h1 { margin-block: 24px; }
    .local { bottom: 12px; }
    .password input { font-size: 16px; }
  }
</style>
