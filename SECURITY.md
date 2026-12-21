# Security policy

## Reporting a vulnerability

Please do not report security problems in public issues. Use
[private vulnerability reporting](https://github.com/mirekholec/app-rack/security/advisories/new) on GitHub or write
to mirek@miroslavholec.cz. Describe the problem and how to reproduce it; you will get an answer within a few days.

## Supported versions

Only the latest version on `main` (image `ghcr.io/mirekholec/app-rack:latest`) gets security fixes.

## Running App Rack safely

- Change the password of the `admin` user right after the first start.
- Serve the app over https when it is reachable from the internet.
- Keep the `data` folder private: it holds the database, the key that signs MCP tokens and the keys that encrypt login
  cookies.
