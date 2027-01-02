import { mount } from 'svelte'
import '@fontsource-variable/manrope'
import './styles.css'
import App from './App.svelte'
import Gallery from './features/gallery/Gallery.svelte'

const target = document.getElementById('app')!
const guest = /^\/a\/([\da-f-]{36})\/?$/i.exec(location.pathname)
if (guest) mount(Gallery, { target, props: { link: guest[1].toLowerCase() } })
else mount(App, { target })
