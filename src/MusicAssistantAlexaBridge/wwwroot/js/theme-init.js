(() => {
  const themeStorageKey = "ma-bridge:theme";
  const sidebarStorageKey = "ma-bridge:sidebar-collapsed";
  const mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");

  const getThemeMode = () => {
    try {
      const value = window.localStorage.getItem(themeStorageKey);
      return value === "light" || value === "dark" ? value : "auto";
    } catch {
      return "auto";
    }
  };

  const applyTheme = () => {
    const mode = getThemeMode();
    const resolved = mode === "auto"
      ? (mediaQuery.matches ? "dark" : "light")
      : mode;
    document.documentElement.dataset.themeMode = mode;
    document.documentElement.dataset.bsTheme = resolved;
  };

  const applySidebarState = () => {
    try {
      if (window.localStorage.getItem(sidebarStorageKey) === "1")
        document.documentElement.classList.add("sidebar-collapsed");
    } catch {
      // Ignore storage errors in restricted browsing contexts.
    }
  };

  applyTheme();
  applySidebarState();
  mediaQuery.addEventListener("change", () => {
    if (getThemeMode() === "auto") applyTheme();
  });
})();
