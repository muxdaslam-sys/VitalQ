# VitalqWeb

This project was generated using [Angular CLI](https://github.com/angular/angular-cli) version 19.2.27.

## Development server

To start a local development server, run:

```bash
ng serve
```

Once the server is running, open your browser and navigate to `http://localhost:4200/`. The application will automatically reload whenever you modify any of the source files.

## Code scaffolding

Angular CLI includes powerful code scaffolding tools. To generate a new component, run:

```bash
ng generate component component-name
```

For a complete list of available schematics (such as `components`, `directives`, or `pipes`), run:

```bash
ng generate --help
```

## Building

To build the project run:

```bash
ng build
```

This will compile your project and store the build artifacts in the `dist/` directory. By default, the production build optimizes your application for performance and speed.

## Production Container Build (Docker & Nginx)

To build the production Nginx container for the Angular application:

```bash
docker build -t vitalq-web:latest .
```

This uses a multi-stage Dockerfile with Node.js 20 Alpine for compilation and Nginx Alpine for serving static assets and proxying `/api` and `/hubs`.

## Running unit tests

To execute the 23 Jasmine unit tests with headless Chrome via Karma, run:

```bash
npm test -- --watch=false --browsers=ChromeHeadlessNoSandbox
```

## Running end-to-end tests

To execute the 6 Microsoft Playwright clinical journey tests (configured via [`playwright.config.ts`](playwright.config.ts) and [`serve.js`](serve.js)), build the bundle and run:

```bash
npm run build && npm run e2e
```

## Additional Resources

For more information on using the Angular CLI, including detailed command references, visit the [Angular CLI Overview and Command Reference](https://angular.dev/tools/cli) page.
