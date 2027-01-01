# Anaya repo map (2027-01-01)

| Repo | Contains | Run |
|---|---|---|
| `sarkarsudiptaai/anaya-platform` | **Backend only**: Gateway + 17 microservices, SQL, docs | VS 2026 multiple startup (all `*.Api` + Gateway) |
| `sarkarsudiptaai/ananya-web-admin` | Admin web (Next.js, port 3000) | VS Code terminal `npm install; npm run dev` |
| `sarkarsudiptaai/ananya-clients` | Storefront (3001), WPF POS, Android MAUI, C# cores | VS Code `storefront` npm; VS 2026 Windows/Android sln |

Clients/admin consume Gateway APIs only (`http://localhost:5000`).
Client setup admin-web-driven: Administration -> Clients setup.
Swagger one Gateway route: http://localhost:5000/swagger

## Local run, individual steps

1. PostgreSQL (5432). 2. `Start-Service RabbitMQ, MongoDB`.
3. Redis exe. 4. Keycloak `kc.bat start-dev --http-port=8080`.
5. Backend VS 2026 F5. 6. Admin web VS Code `npm run dev` :3000.
7. Storefront VS Code `npm run dev` :3001. 8. WPF VS 2026. 9. Android VS 2026.

## Frontend extraction status

Admin web extracted to `ananya-web-admin` 2027-01-01 (snapshot).
`frontend/anaya-web` in this repo is **deprecated pointer only** until
Babi clones web-admin and proves run; then it will be removed.
Auth notes: Keycloak redirect `http://localhost:3000/auth/callback`
unchanged (same port), httpOnly cookies move with app, `GATEWAY_URL`
env per environment. Contract changes now need cross-repo coordination:
backend first, then admin/clients.
