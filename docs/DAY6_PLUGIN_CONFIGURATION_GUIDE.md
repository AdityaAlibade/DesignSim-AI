# DesignSim AI — Plugin Configuration Guide

## Configuration File Location & Precedence
[PluginConfiguration.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/PluginConfiguration.cs) resolves configuration without hardcoded development paths:
1. Optional `DESIGNSIM_PLUGIN_CONFIG` environment variable pointing to an explicit JSON file.
2. Co-located `DesignSim.Plugin.config.json` next to `DesignSim.Plugin.dll`.
3. Safe built-in defaults (`http://127.0.0.1:8000`, `60s`, `5s`, `1` retry, `Info`).
4. Optional `DESIGNSIM_BACKEND_URL` environment variable overrides `backend_url` **only** if it parses as a valid `http://` or `https://` URI.

---

## Supported Keys (`DesignSim.Plugin.config.json`)

```json
{
  "backend_url": "http://127.0.0.1:8000",
  "request_timeout_seconds": 60,
  "health_check_timeout_seconds": 5,
  "readonly_retry_count": 1,
  "log_level": "Info"
}
```

| Key | Allowed Values | Default | Controlled Error Fallback |
|---|---|---|---|
| `backend_url` | Valid `http://` or `https://` URL | `http://127.0.0.1:8000` | Rejects non-HTTP schemes / malformed URLs; reverts to default with logged warning. |
| `request_timeout_seconds` | Integer `5..300` | `60` | Out-of-range / negative values revert to `60` with warning. |
| `health_check_timeout_seconds` | Integer `1..30` | `5` | Out-of-range values revert to `5` with warning. |
| `readonly_retry_count` | Integer `0..2` | `1` | Applies strictly to read-only `GET` requests (`/history`, `/designs/{id}`). `POST` mutations never auto-retry. |
| `log_level` | `Debug`, `Info`, `Warning`, `Error` | `Info` | Unsupported strings revert cleanly to `Info`. |

> [!IMPORTANT]
> **Security Rule**: Never store Gemini API keys, authentication tokens, or database credentials inside `DesignSim.Plugin.config.json`. All AI provider credentials reside exclusively in `backend\.env`.

---

## Log Output Location
Structured bounded telemetry is written via [PluginLogger.cs](file:///c:/Users/aliba/Desktop/DesignSim-AI/plugin/DesignSim.Plugin/Services/PluginLogger.cs) to:
```text
%LOCALAPPDATA%\DesignSimAI\logs\designsim-plugin.log
```
Files rotate at `1 MB` into a single `designsim-plugin.log.1` archive to prevent unbounded growth.
