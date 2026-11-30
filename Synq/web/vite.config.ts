import { defineConfig, loadEnv, type ProxyOptions } from 'vite'
import react from '@vitejs/plugin-react'

// VITE_API_TARGET=mock    → Prism mock (:4010, 1 savaitę)
// VITE_API_TARGET=backend → gateway per docker compose (:8080)
export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), '')
  const useMock = env.VITE_API_TARGET !== 'backend'

  const proxy: Record<string, ProxyOptions> = useMock
    ? {
        // Prism tarnauja keliais be /api/v1 prefikso
        '/api/v1': {
          target: 'http://localhost:4010',
          changeOrigin: true,
          rewrite: (path) => path.replace(/^\/api\/v1/, ''),
          // Prism grąžina „Set-Cookie: string“, todėl proxy jį pakeičia tikru synq_session cookie.
          // Taip mock režime sesija elgiasi kaip su backend'u: išlieka perkrovus puslapį,
          // dingsta atsijungus, o be jos apsaugoti endpoint'ai grąžina 401.
          configure: (server) => {
            server.on('proxyRes', (proxyRes, req) => {
              const url = req.url ?? ''
              const ok = (proxyRes.statusCode ?? 500) < 300
              const signedIn = req.method === 'POST' && /\/(sessions|users)(\?|$)/.test(url)
              const signedOut = req.method === 'DELETE' && /\/sessions\/current(\?|$)/.test(url)
              if (ok && signedIn) {
                proxyRes.headers['set-cookie'] = ['synq_session=mock; Path=/api; HttpOnly; SameSite=Strict']
              } else if (ok && signedOut) {
                proxyRes.headers['set-cookie'] = ['synq_session=; Path=/api; HttpOnly; SameSite=Strict; Max-Age=0']
              } else {
                delete proxyRes.headers['set-cookie']
              }
            })
          },
        },
      }
    : {
        '/api': { target: 'http://localhost:8080', changeOrigin: false, ws: true },
      }

  return {
    plugins: [react()],
    server: {
      port: 5173,
      proxy,
    },
  }
})
