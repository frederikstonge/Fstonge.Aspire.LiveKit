import logging
import os
from dotenv import load_dotenv

from livekit import agents
from livekit.agents import (
    Agent,
    AgentServer,
    AgentSession,
    JobContext,
    JobProcess,
    cli,
)
from livekit.plugins import openai, silero

load_dotenv()
logger = logging.getLogger("livekit-voice-agent")

server = AgentServer()


def required_env(name: str) -> str:
    value = os.environ.get(name)
    if not value or not value.strip():
        raise ValueError(f"{name} must be configured")
    return value


def prewarm(proc: JobProcess):
    """Preload models before handling incoming jobs for reduced latency."""
    proc.userdata["vad"] = silero.VAD.load()


server.setup_fnc = prewarm


@server.rtc_session(agent_name="python-voice-agent")
async def entrypoint(ctx: JobContext):
    """Main worker entrypoint executed when a job is assigned to this worker."""
    logger.info(f"Connecting to room: {ctx.room.name}")
    await ctx.connect()

    endpoint = required_env("AZURE_OPENAI_ENDPOINT").rstrip("/")
    if not endpoint.endswith("/openai/v1"):
        endpoint += "/openai/v1"
    endpoint += "/"

    session = AgentSession(
        vad=ctx.proc.userdata.get("vad") or silero.VAD.load(),
        stt=openai.STT(
            model=required_env("AZURE_OPENAI_STT_DEPLOYMENT"),
            base_url=endpoint,
            api_key=required_env("AZURE_OPENAI_API_KEY"),
        ),
        llm=openai.LLM(
            model=required_env("AZURE_OPENAI_DEPLOYMENT"),
            base_url=endpoint,
            api_key=required_env("AZURE_OPENAI_API_KEY"),
        ),
        tts=openai.TTS.with_azure(
            model="gpt-4o-mini-tts",
            azure_deployment=required_env("AZURE_OPENAI_TTS_DEPLOYMENT"),
            azure_endpoint=endpoint.removesuffix("/openai/v1/"),
            api_version=required_env("OPENAI_API_VERSION"),
            api_key=required_env("AZURE_OPENAI_API_KEY"),
        ),
    )

    agent = Agent(
        instructions=(
            "You are a friendly and helpful voice AI assistant powered by LiveKit and .NET Aspire. "
            "Your output will be converted to speech. Keep responses concise, warm, and natural."
        )
    )

    await session.start(room=ctx.room, agent=agent)
    await session.generate_reply(instructions="Greet the user and offer your assistance.")


if __name__ == "__main__":
    cli.run_app(server)
