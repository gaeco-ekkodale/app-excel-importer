// ============================================================================
// Environment Variables
// ============================================================================
// Add new variables here.

// Variables required in production/Docker. Will be injected as placeholders
// at build time and replaced at Docker runtime via docker-compose.yml.
// All variables must have the VITE_ prefix.
export const ENV_SCHEMA = {
  VITE_API_URL: null,
} as const;

// Variables only used in StandaloneApp (local development / standalone mode).
// StandaloneApp is NOT exported via module federation and therefore these
// variables do NOT need to be provided in Docker. Set them in .env.
export const DEV_ONLY_ENV_SCHEMA = {
  VITE_KEYCLOAK_AUTHORITY: null,
  VITE_KEYCLOAK_CLIENT_ID: null,
  // Only StandaloneApp reads this - it builds the mock host's routes from it. The federated
  // bundle never mentions it, so there is no placeholder for it in the image and requiring it
  // in Docker only made the container refuse to start over a value nothing would have read.
  VITE_MOUNT_PATH: null,
} as const;

// ============================================================================
// Derived TypeScript Types (Do not modify below this line)
// ============================================================================

type GeneratedEnv = {
  readonly [K in keyof typeof ENV_SCHEMA]: string;
} & {
  readonly [K in keyof typeof DEV_ONLY_ENV_SCHEMA]: string;
};

declare global {
  interface ImportMetaEnv extends GeneratedEnv {}
  interface ImportMeta {
    readonly env: ImportMetaEnv;
  }
}

export {};
