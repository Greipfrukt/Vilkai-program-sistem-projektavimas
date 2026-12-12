/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** API base URL baked in at build time; defaults to "/api/v1" on the same origin. */
  readonly VITE_API_BASE_URL?: string;
}

interface ImportMeta {
  readonly env: ImportMetaEnv;
}
