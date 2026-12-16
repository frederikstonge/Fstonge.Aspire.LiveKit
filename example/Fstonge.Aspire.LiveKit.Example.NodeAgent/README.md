# LiveKit Agent Example (Node.js)

This example demonstrates how to build and run an AI agent using LiveKit's Node.js Agent Framework (`@livekit/agents`) and orchestrate it through .NET Aspire.

The agent initializes LiveKit's Pino logger with pretty output disabled, so its
logs are emitted as JSON lines. Numeric Pino levels are mapped by the Aspire
log forwarder (for example, `30` is Information and `40` is Warning).

## Setup

1. Install dependencies:
   ```bash
   npm install
   ```

2. Configure `LIVEKIT_URL`, `LIVEKIT_API_KEY`, `LIVEKIT_API_SECRET`,
   `AZURE_OPENAI_API_KEY`, `AZURE_OPENAI_ENDPOINT`, `AZURE_OPENAI_DEPLOYMENT`,
   `OPENAI_API_VERSION`, `AZURE_OPENAI_STT_DEPLOYMENT`, and
   `AZURE_OPENAI_TTS_DEPLOYMENT` in the environment or a local `.env` file.
   The endpoint can be the resource root or its `/openai/v1/` URL.
   `OPENAI_API_VERSION` is used for TTS, not the v1 LLM or STT.

3. Run in development mode:
   ```bash
   npm run dev
   ```

## Aspire Orchestration

The example AppHost passes these settings through Aspire parameters. See the
[agents guide](../../docs/livekit-agents.md) for configuration instructions.
