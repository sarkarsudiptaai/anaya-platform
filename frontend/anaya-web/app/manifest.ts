import type { MetadataRoute } from 'next';

// Installable PWA manifest (S-E4.1). HTTPS (or localhost) required by
// browsers for install; the service worker caches the shell so the
// till opens offline.
export default function manifest(): MetadataRoute.Manifest {
  return {
    name: 'Anaya Living POS',
    short_name: 'Anaya POS',
    description:
      'Anaya Living retail platform — tills, stock, money and reports, offline-first.',
    start_url: '/app/pos/sell',
    scope: '/',
    display: 'standalone',
    background_color: '#0b1220',
    theme_color: '#0b1220',
    icons: [
      { src: '/icon-192.png', sizes: '192x192', type: 'image/png' },
      { src: '/icon-512.png', sizes: '512x512', type: 'image/png' },
      {
        src: '/icon-512.png',
        sizes: '512x512',
        type: 'image/png',
        purpose: 'maskable',
      },
    ],
  };
}
