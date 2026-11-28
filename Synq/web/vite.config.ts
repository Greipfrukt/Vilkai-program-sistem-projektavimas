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
          // Prism neišduoda tikro synq_session cookie, todėl proxy jį prideda pats.
          // GET /sessions/current paliekamas be cookie: paleidus aplikaciją rodomas prisijungimo langas.
          configure: (server) => {
            server.on('proxyReq', (proxyReq, req) => {
              const restoringSession = req.method === 'GET' && /\/sessions\/current(\?|$)/.test(req.url ?? '')
              if (!restoringSession) proxyReq.setHeader('cookie', 'synq_session=mock')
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
