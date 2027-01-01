# Anaya repo map (2027-01-01)

| Repo | Contains | Run |
|---|---|---|
| `sarkarsudiptaai/anaya-platform` | Backend: Gateway + 17 microservices, SQL, **admin web** (`frontend/anaya-web`, port 3000) | VS 2026 multiple startup (backend); VS Code terminal `npm run dev` in `frontend\anaya-web` |
| `sarkarsudiptaai/ananya-clients` | Client apps: storefront (Next.js, port 3001), WPF POS till, Android MAUI handheld, shared C# cores | VS Code terminal `npm run dev` in `storefront`; VS 2026 `Anaya.Clients.Windows.sln` (WPF) / `Anaya.Clients.Android.sln` (Android) |

Clients consume Gateway APIs only (`http://localhost:5000`). Client setup is
admin-web-driven: Administration → Clients setup (storefront store/enable/test,
WPF/Android versions + device enrolment). No manual `.env.local` tenant/store
editing; storefront discovers config from Admin.

## Local run, individual steps

1. PostgreSQL service up (5432).
2. `Start-Service RabbitMQ, MongoDB`
3. Redis exe from WinGet packages folder.
4. Keycloak `kc.bat start-dev --http-port=8080`.
5. Backend manually from VS 2026 (all `*.Api` + Gateway, multiple startup).
6. Admin web from VS Code terminal: `cd frontend\anaya-web; npm run dev` → http://localhost:3000
7. Storefront from VS Code terminal: `cd storefront; npm install; npm run dev` → http://localhost:3001
8. WPF POS: VS 2026 open `Anaya.Clients.Windows.sln`, build/run `Anaya.Pos.Wpf`.
9. Android: VS 2026 open `Anaya.Clients.Android.sln` (MAUI workload).

Swagger, one Gateway route: http://localhost:5000/swagger

## Frontend extraction assessment

Question: move admin web out of platform repo into its own repo?

What it would break / cost:
- Auth: Keycloak redirect `http://localhost:3000/auth/callback`, httpOnly
  cookies, Identity JWT exchange — all move with the app, but redirect URIs,
  cookie domain and CORS must be re-registered per environment.
- Gateway coupling: admin web calls Gateway server-side (`GATEWAY_URL`);
  contract changes would need cross-repo version coordination instead of one
  atomic commit (today backend+admin fixes land together, e.g. Clients setup).
- Build/CI: separate npm install, env, deployment pipeline; version skew risk
  between admin UI and backend permissions/catalog.
- History: push route cannot move history; new repo starts as snapshot.

Recommendation: **keep admin web in anaya-platform** (platform = backend +
admin, as Babi framed it). Client-facing apps already live in
ananya-clients, which was the unmanageable manual part. Revisit extraction
only if admin gets a separate team/release cadence; migration then is:
snapshot `frontend/anaya-web` to new repo, re-register Keycloak redirects,
pin Gateway contract version, dual-run, then remove from platform.
