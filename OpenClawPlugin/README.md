# OpenClaw plugin bundle

The desktop app can install an **OpenClaw** plugin that talks to ApiCargo’s management API. The installer script (Settings → Management API → download install script) copies files from:

```
<app directory>/OpenClawPlugin/ApiCargo/
```

That folder must contain a Node package (`package.json`, entry `index.js`, etc.).

This public repository does **not** currently include the plugin sources. To ship OpenClaw support in a release build:

1. Place the built plugin under `OpenClawPlugin/ApiCargo/`, or
2. Publish a separate plugin package and document manual installation.

If the bundle is missing, the in-app installer exits with “Bundled OpenClaw plugin was not found” — the rest of ApiCargo still works.