(() => {
  const storageKey = "ma-bridge:theme";
  const mediaQuery = window.matchMedia("(prefers-color-scheme: dark)");

  const getSavedTheme = () => {
    try {
      const value = window.localStorage.getItem(storageKey);
      return value === "light" || value === "dark" ? value : null;
    } catch {
      return null;
    }
  };

  const applyTheme = () => {
    const theme = getSavedTheme() || (mediaQuery.matches ? "dark" : "light");
    document.documentElement.dataset.bsTheme = theme;
  };

  applyTheme();
  mediaQuery.addEventListener("change", () => {
    if (!getSavedTheme()) applyTheme();
  });
})();
