# LiveKit Voice Agent Example (Python)

This example demonstrates how to build and run an AI voice assistant using LiveKit's Agent Framework and orchestrate it through .NET Aspire.

## Features
- **Voice Pipeline**: Real-time conversational AI combining Silero VAD (Voice Activity Detection), Azure OpenAI Speech-to-Text (STT), an Azure OpenAI LLM, and Azure OpenAI Text-to-Speech (TTS).
- **Auto-Subscription**: Subscribes to participant audio tracks and streams synthetic audio back into the room.
- **Aspire Integration**: Automatically receives `LIVEKIT_URL`, `LIVEKIT_API_KEY`, and `LIVEKIT_API_SECRET` from the parent LiveKit server resource in the Aspire AppHost.

## Local Setup (Independent Run)

1. Create and activate a Python virtual environment:
   ```bash
   python -m venv .venv
   # Windows:
   .venv\Scripts\activate
   # Linux/macOS:
   source .venv/bin/activate
   ```

2. Install dependencies:
   ```bash
   pip install -r requirements.txt
   ```

3. Configure environment variables (or provide via Aspire AppHost):
   ```bash
   LIVEKIT_URL=http://localhost:7880
   LIVEKIT_API_KEY=your-api-key
   LIVEKIT_API_SECRET=your-api-secret
   AZURE_OPENAI_API_KEY=your-azure-openai-api-key
   AZURE_OPENAI_ENDPOINT=https://your-resource.openai.azure.com/
   AZURE_OPENAI_DEPLOYMENT=your-model-deployment
   OPENAI_API_VERSION=your-tts-api-version
   AZURE_OPENAI_STT_DEPLOYMENT=your-stt-deployment
   AZURE_OPENAI_TTS_DEPLOYMENT=your-tts-deployment
   ```
   The endpoint can be the resource root or its `/openai/v1/` URL.
   `OPENAI_API_VERSION` is used for TTS, not the v1 LLM or STT.

4. Run the agent worker in development mode:
   ```bash
   python main.py dev
   ```

## Aspire Orchestration

The example AppHost passes these settings through Aspire parameters. See the
[agents guide](../../docs/livekit-agents.md) for configuration instructions.

