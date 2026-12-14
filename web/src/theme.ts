import { ref } from 'vue'

export type ThemePreference = 'system' | 'light' | 'dark'
const key = 'englishnews-theme'
function readPreference(): ThemePreference {
  try {
    const saved = localStorage.getItem(key)
    return saved === 'light' || saved === 'dark' ? saved : 'system'
  } catch { return 'system' }
}
export const themePreference = ref<ThemePreference>(readPreference())
export function applyTheme() {
  document.documentElement.dataset.theme = themePreference.value
}
export function setTheme(value: ThemePreference) {
  themePreference.value = value
  try { localStorage.setItem(key, value) } catch { /* 儲存受限時仍可在本次切換。 */ }
  applyTheme()
}
applyTheme()
