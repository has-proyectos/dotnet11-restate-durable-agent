# 🛡️ Durable AI Agent en .NET 11 + Restate + Ollama (Zero-Config)

Implementación de referencia de un **Agente de IA con Ejecución Durable (*Durable Execution*)** construido con **.NET 11 (Preview)**, **Restate SDK** y **Ollama (`qwen2.5:0.5b`)** corriendo 100% local y sin dependencias de APIs externas ni tokens.

Este proyecto demuestra cómo reemplazar arquitecturas distribuidas complejas (colas externas, Redis para estado, patrones *Outbox* y *Sagas* manuales) por **Virtual Objects** resilientes capaces de sobrevivir a fallos parciales de inferencia LLM y caídas abruptas del proceso .NET sin perder progreso ni repetir llamadas costosas.

---

## 🏗️ Arquitectura del Sistema

```text
┌───────────────────────────┐      HTTP/1.1 (9085)      ┌──────────────────────────────────┐
│  Demo Visual & Chaos UI   │ ────────────────────────► │       ASP.NET Core (.NET 11)     │
│  (wwwroot/index.html)     │                           │  - Proxy Ingress & Chaos API     │
└───────────────────────────┘                           │  - Auto-Registro en Restate      │
                                                        └────────────────┬─────────────────┘
                                                                         │ HTTP/2 (h2c :9080)
                                                                         ▼
┌───────────────────────────┐      HTTP/1.1 (11434)     ┌──────────────────────────────────┐
│   Ollama Local Runtime    │ ◄──────────────────────── │          Restate Server          │
│   Modelo: qwen2.5:0.5b    │   ctx.Run("clause-N")     │  - Journal Determinista          │
│   (100% Offline / Gratis) │                           │  - Virtual Object State (KV)     │
└───────────────────────────┘                           │  - Reintentos & Timers Durables  │
                                                        └──────────────────────────────────┘
```




### Decisiones Clave de Ingeniería
* **Checkpoints Granulares (`ctx.Run`):** Cada cláusula evaluada por el LLM se encapsula en un bloque durable independiente. Si falla la inferencia en la Cláusula #3, Restate reintenta **únicamente** ese bloque sin volver a ejecutar las cláusulas #1 y #2.
* **Estado Persistido sin Base de Datos Externa (`ctx.Set` / `ctx.Get`):** El progreso (`1/5` → `5/5`), severidades y veredicto ejecutivo viven dentro del *Virtual Object* de Restate con concurrencia aislada por clave de contrato (`ctx.Key`).
* **Optimización de Inferencia LLM en CPU (`MaxOutputTokens` & *One-Shot Prompting*):** Se acotó la generación a `MaxOutputTokens = 35–45` con `Temperature = 0.1f` y ejemplos *One-Shot* deterministas, reduciendo la latencia por cláusula en más de un 75% en entornos sin GPU y evitando alucinaciones de formato.
* **Abstracción Agnóstica del Proveedor IA (`Microsoft.Extensions.AI`):** El agente depende exclusivamente de la interfaz estándar `IChatClient`, permitiendo migrar de Ollama local hacia OpenAI, Azure OpenAI o Anthropic sin alterar una sola línea de la lógica durable.
* **Auto-Registro de Despliegue (*Self-Registration*):** Al iniciar Kestrel en HTTP/2 (`h2c`), la aplicación .NET se auto-registra automáticamente contra la Admin API de Restate (`:9070/deployments`), eliminando pasos manuales de configuración.
* **Chaos Engineering Integrado:** Incluye un endpoint `/api/demo/crash` (`💥 Matar Servidor .NET`) para demostrar recuperación automática ante caídas reales del proceso en mitad de una ejecución.
* **Cero Fricción (*Zero-Config*):** Mediante `.devcontainer/devcontainer.json`, GitHub Codespaces levanta automáticamente Docker-in-Docker, Restate Server, Ollama y descarga el modelo ligero `qwen2.5:0.5b` (397 MB).

---

## 🚀 Cómo Ejecutarlo en 1 Clic (GitHub Codespaces)

1. Haz clic en el botón **Open in GitHub Codespaces** arriba (o en **Code → Codespaces → Create codespace on main**).
2. Espera ~1 minuto a que el entorno inicialice los contenedores (`restate` y `ollama`) y descargue `qwen2.5:0.5b`.
3. Ejecuta la aplicación .NET 11 en la terminal:
   ```bash
   dotnet run
   ```
   *(El servicio se registrará automáticamente en Restate Server al iniciar).*
4. Abre la pestaña **Ports** en VS Code y haz clic en el icono del navegador (🌐) en:
   * **Puerto `9085`:** **Demo Visual Interactivo** (auditoría de cláusulas, monitoreo en vivo y botón de caída).
   * **Puerto `9070`:** **Dashboard Oficial de Restate** (inspección de estado KV y línea de tiempo de invocaciones).

---

## 💡 Puntos a Tener en Cuenta al Probar

* **Tiempo de inicialización en Codespaces nuevo:**
  * Dale **60 segundos** tras cargar el editor para que el script de inicio termine de descargar el modelo `qwen2.5:0.5b` dentro de Ollama (puedes verificarlo con `docker exec ollama ollama list`).
  * La **primera evaluación** tardará ~15–20 segundos mientras Ollama carga el modelo en memoria RAM (*cold start*); a partir de la segunda evaluación, cada cláusula responderá en ~1–2 segundos.
* **Usa IDs de contrato distintos por prueba:**
  * Como Restate persiste el historial y estado de cada entidad por su clave (`contrato-batch-01`, `contrato-batch-02`, etc.), si deseas repetir la demostración desde cero en la misma sesión, simplemente cambia el número del ID en el cuadro de texto de la interfaz web.

---

## 🧪 Escenarios de Resiliencia a Probar

1. **Fallo Transitorio del LLM (Cláusula #3):** Mantén activado el *checkbox* de simulación de fallo y presiona **`▶ Evaluar 5 Cláusulas en Paralelo`**. Observa en la terminal cómo la Cláusula #3 lanza una excepción simulada y Restate la recupera automáticamente sin repetir las anteriores.
2. **Caída Abrupta del Proceso .NET:** Cuando aparezca el aviso amarillo **`⚠️ CHECKPOINT GUARDADO`**, pulsa **`💥 Matar Servidor .NET`**. Luego vuelve a ejecutar `dotnet run` en la terminal y observa cómo la interfaz detecta la recuperación y finaliza el veredicto consolidado intacto.

---

## 🛠️ Stack Tecnológico
* **.NET 11 Preview** & **C# 14** (`Minimal APIs`, `System.Text.Json`)
* **Restate SDK for .NET (`0.5.0`)** (`VirtualObject`, `ctx.Run`, `ctx.Sleep`, `SharedHandler`)
* **Microsoft.Extensions.AI** + **Ollama (`qwen2.5:0.5b`)**
* **Docker-in-Docker** & **GitHub Codespaces DevContainers**
