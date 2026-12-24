// Match the last workspace theme before the first paint, even before sign-in.
try {
  if (window.localStorage.getItem('ligare-color-scheme') === 'DARK') {
    document.documentElement.classList.add('theme-dark')
    document.documentElement.style.colorScheme = 'dark'
    document.getElementById('dark-theme-stylesheet').disabled = false
  }
} catch {
  // Storage may be disabled. Keep the default light theme.
}
