<script lang="ts">
  import { onMount } from 'svelte'
  import { Client } from './lib/api/client'
  import type { Session } from './lib/api/contracts'
  import Login from './features/login/Login.svelte'
  import Workspace from './features/Workspace.svelte'

  let session = $state.raw<Session | null>(null)
  let checking = $state(true)
  let expired = $state(false)
  const client = new Client(() => {
    expired = true
    void connect()
  })

  async function connect() {
    checking = true
    session = null
    try {
      session = await client.session()
    } catch {
      session = null
    } finally {
      checking = false
    }
  }

  async function logout() {
    await client.logout()
    expired = false
    history.replaceState(null, '', location.pathname)
    await connect()
  }

  onMount(() => { void connect() })
</script>

{#if session?.authenticated}
  <Workspace {client} {logout} />
{:else}
  <Login {client} {session} {checking} {expired} retry={connect} onsuccess={active => session = active} />
{/if}
