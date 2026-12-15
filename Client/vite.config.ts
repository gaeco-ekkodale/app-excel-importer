// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";
import { federation } from "@module-federation/vite";
import { ENV_SCHEMA } from "./env.d";

// https://vite.dev/config/
export default defineConfig(({ mode }) => {
  const define: Record<string, string> = {};

  if (mode === "production") {
    // In production: use placeholders that are replaced at Docker runtime by
    // _docker/docker-entrypoint.sh, so one image serves every environment.
    Object.keys(ENV_SCHEMA).forEach((key) => {
      const placeholder = `${key}_PLACEHOLDER`;
      define[`import.meta.env.${key}`] = JSON.stringify(placeholder);
    });
  }
  // In development: Vite loads the values from .env

  return {
    resolve: {
      alias: {
        "@": "/src",
        "@api": "/src/api",
      },
    },
    define,
    plugins: [
      react(),
      tailwindcss(),
      federation({
        name: "excel-importer",
        // Same path as before, so the app.mfe.entrypointPath labels stay valid.
        filename: "assets/remoteEntry.js",
        // Modules to expose
        exposes: {
          "./App": "./src/App.tsx",
        },
        // Must match the PluginHost: one React tree, one router, one auth context.
        shared: {
          react: { singleton: true },
          "react-dom": { singleton: true },
          "react-router-dom": { singleton: true },
          "react-oidc-context": { singleton: true },
        },
        dts: false,
      }),
    ],
    build: {
      target: "esnext",
      rolldownOptions: {
        input: {}, // No entries, to avoid generating a classic bundle
        // Minified without the compress pass: docker-entrypoint.sh replaces the VITE_*_PLACEHOLDER
        // strings at container start, and compression rewrites them
        // (obj?.["X_PLACEHOLDER"] becomes obj?.X_PLACEHOLDER).
        output: { minify: { compress: false, mangle: true, codegen: true } },
      },
    },
    server: {
      host: "localhost",
      port: 3001,
      headers: {
        "Access-Control-Allow-Origin": "*",
      },
    },
  };
});
