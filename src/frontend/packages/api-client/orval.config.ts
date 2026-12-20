import { defineConfig } from 'orval';

// Regenerate after API changes: run the API, then `npm run fetch:api && npm run gen:api` from src/frontend.
export default defineConfig({
  medix: {
    input: './openapi.json',
    output: {
      mode: 'tags-split',
      target: './src/generated/endpoints.ts',
      schemas: './src/generated/model',
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      override: {
        mutator: { path: './src/http.ts', name: 'medixFetch' },
      },
    },
  },
});
