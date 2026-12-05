## Summary
<!-- Describe the changes in this pull request and link any related issue (e.g., Closes #12). -->

## Verification Checklist
- [ ] `dotnet build CyberLaunch.sln -c Release` succeeds with 0 errors and 0 new warnings
- [ ] `dotnet test CyberLaunch.sln -c Release --no-build` passes all unit tests
- [ ] Zero idle CPU & GPU invariant preserved when overlay/search are hidden (`scripts/verify-idle-cpu.ps1` passes if runtime/hook/UI lifecycle changed)
- [ ] `Win+*` system chords (`Win+D`, `Win+E`, `Win+Shift+S`, etc.) and clean hook removal verified if input hooks changed
- [ ] Mixed-DPI (`PerMonitorV2`) positioning verified if overlay/search/monitor logic changed
- [ ] `src/CyberLaunch.App/locales/en.json` and `ru.json` keys updated if UI strings were added or changed
