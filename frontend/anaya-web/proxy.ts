// Route protection for /app/* — Next.js 16 `proxy.ts` convention
// (middleware.ts is deprecated and renamed to Proxy; see the installed
// docs in node_modules/next/dist/docs/app/getting-started/proxy.md).
//
// This is an optimistic check only: it redirects to /login when the
// access-token cookie is absent. It does NOT validate the token — each
// service still enforces its own permissions, and pages must check
// auth inside Server Components / Server Functions as well.
import { NextResponse } from 'next/server';
import type { NextRequest } from 'next/server';

// Must match ACCESS_TOKEN_COOKIE in lib/gateway.ts. Kept as a literal
// here on purpose: Proxy should not import shared app modules.
const ACCESS_TOKEN_COOKIE = 'anaya_access_token';

export function proxy(request: NextRequest) {
  const token = request.cookies.get(ACCESS_TOKEN_COOKIE)?.value;
  if (!token) {
    return NextResponse.redirect(new URL('/login', request.url));
  }
  return NextResponse.next();
}

export const config = {
  matcher: '/app/:path*',
};
