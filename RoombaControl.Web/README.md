# RoombaControl.Web

The Vue 3 + TypeScript dashboard frontend for **roomba-dashboard**. It builds into the
ASP.NET API's `wwwroot` (see `vite.config.ts`) and is served from the same origin in
production.

See the [root README](../README.md) for setup, running, and the full project overview.

```bash
npm install
npm run dev     # dev server on http://localhost:5173 (proxies /api + /hub to :5180)
npm run build   # outputs the SPA into ../RoombaControl.Api/wwwroot
```
