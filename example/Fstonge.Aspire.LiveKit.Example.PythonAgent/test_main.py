import json
import unittest
from types import SimpleNamespace
from unittest.mock import AsyncMock, MagicMock, patch

import httpx
from livekit.agents import llm as livekit_llm
from livekit import rtc

import main


class AzureOpenAiConfigurationTests(unittest.IsolatedAsyncioTestCase):
    async def test_agent_passes_azure_configuration_to_all_models(self):
        context = SimpleNamespace(
            room=SimpleNamespace(name="test-room"),
            connect=AsyncMock(),
            proc=SimpleNamespace(userdata={"vad": object()}),
        )
        session = MagicMock(start=AsyncMock(), generate_reply=AsyncMock())
        settings = {
            "AZURE_OPENAI_DEPLOYMENT": "deployment",
            "OPENAI_API_VERSION": "2024-10-21",
            "AZURE_OPENAI_API_KEY": "test-key",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_TTS_DEPLOYMENT": "speech-output",
        }

        for endpoint in (
            "https://example.openai.azure.com/",
            "https://example.openai.azure.com/openai/v1",
            "https://example.openai.azure.com/openai/v1/",
        ):
            with (
                self.subTest(endpoint=endpoint),
                patch.dict("os.environ", {**settings, "AZURE_OPENAI_ENDPOINT": endpoint}, clear=True),
                patch.object(main.openai, "STT") as stt,
                patch.object(main.openai.TTS, "with_azure") as tts,
                patch.object(main.openai, "LLM") as llm,
                patch.object(main, "AgentSession", return_value=session),
                patch.object(main, "Agent"),
            ):
                await main.entrypoint(context)

            llm.assert_called_once_with(
                model="deployment",
                base_url="https://example.openai.azure.com/openai/v1/",
                api_key="test-key",
            )
            stt.assert_called_once_with(
                model="speech-input",
                base_url="https://example.openai.azure.com/openai/v1/",
                api_key="test-key",
            )
            tts.assert_called_once_with(
                model="gpt-4o-mini-tts",
                azure_deployment="speech-output",
                azure_endpoint="https://example.openai.azure.com",
                api_version="2024-10-21",
                api_key="test-key",
            )
        self.assertEqual(session.start.await_count, 3)

    async def test_llm_sends_v1_chat_request(self):
        context = SimpleNamespace(
            room=SimpleNamespace(name="test-room"),
            connect=AsyncMock(),
            proc=SimpleNamespace(userdata={"vad": object()}),
        )
        session = MagicMock(start=AsyncMock(), generate_reply=AsyncMock())
        settings = {
            "AZURE_OPENAI_DEPLOYMENT": "custom-deployment",
            "AZURE_OPENAI_ENDPOINT": "https://example.openai.azure.com/openai/v1/",
            "OPENAI_API_VERSION": "2024-10-21",
            "AZURE_OPENAI_API_KEY": "test-key",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_TTS_DEPLOYMENT": "speech-output",
        }
        requests = []

        async def send(client, request, **kwargs):
            requests.append(request)
            return httpx.Response(
                200,
                headers={"content-type": "text/event-stream"},
                content=b"data: [DONE]\n\n",
                request=request,
            )

        with (
            patch.dict("os.environ", settings, clear=True),
            patch.object(main.openai, "STT"),
            patch.object(main.openai.TTS, "with_azure"),
            patch.object(main, "AgentSession", return_value=session) as create_session,
            patch.object(main, "Agent"),
            patch.object(httpx.AsyncClient, "send", send),
        ):
            await main.entrypoint(context)
            model = create_session.call_args.kwargs["llm"]
            chat_ctx = livekit_llm.ChatContext()
            chat_ctx.add_message(role="user", content="Hello")
            async for _ in model.chat(chat_ctx=chat_ctx):
                pass
            await model.aclose()

        self.assertEqual(len(requests), 1)
        request = requests[0]
        self.assertEqual(str(request.url), "https://example.openai.azure.com/openai/v1/chat/completions")
        self.assertEqual(request.headers["authorization"], "Bearer test-key")
        self.assertEqual(json.loads(request.content)["model"], "custom-deployment")

    async def test_stt_sends_v1_transcription_request(self):
        context = SimpleNamespace(
            room=SimpleNamespace(name="test-room"),
            connect=AsyncMock(),
            proc=SimpleNamespace(userdata={"vad": object()}),
        )
        settings = {
            "AZURE_OPENAI_DEPLOYMENT": "deployment",
            "AZURE_OPENAI_ENDPOINT": "https://example.openai.azure.com/openai/v1/",
            "OPENAI_API_VERSION": "2024-10-21",
            "AZURE_OPENAI_API_KEY": "test-key",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_TTS_DEPLOYMENT": "speech-output",
        }
        requests = []

        async def send(client, request, **kwargs):
            body = await request.aread()
            requests.append((request, body))
            return httpx.Response(200, json={"text": "Hello"}, request=request)

        with (
            patch.dict("os.environ", settings, clear=True),
            patch.object(main.openai, "LLM"),
            patch.object(main.openai.TTS, "with_azure"),
            patch.object(main, "AgentSession") as create_session,
            patch.object(main, "Agent"),
            patch.object(httpx.AsyncClient, "send", send),
        ):
            create_session.return_value = MagicMock(start=AsyncMock(), generate_reply=AsyncMock())
            await main.entrypoint(context)
            stt = create_session.call_args.kwargs["stt"]
            frame = rtc.AudioFrame(data=bytes(3200), sample_rate=16000, num_channels=1, samples_per_channel=1600)
            result = await stt.recognize(frame)
            await stt.aclose()

        self.assertEqual(result.alternatives[0].text, "Hello")
        self.assertEqual(len(requests), 1)
        request, body = requests[0]
        self.assertEqual(str(request.url), "https://example.openai.azure.com/openai/v1/audio/transcriptions")
        self.assertEqual(request.headers["authorization"], "Bearer test-key")
        self.assertIn(b'name="model"\r\n\r\nspeech-input\r\n', body)

    async def test_agent_requires_tts_api_version(self):
        context = SimpleNamespace(
            room=SimpleNamespace(name="test-room"),
            connect=AsyncMock(),
            proc=SimpleNamespace(userdata={"vad": object()}),
        )
        settings = {
            "AZURE_OPENAI_ENDPOINT": "https://example.openai.azure.com/",
            "AZURE_OPENAI_DEPLOYMENT": "deployment",
            "AZURE_OPENAI_API_KEY": "test-key",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_TTS_DEPLOYMENT": "speech-output",
            "AZURE_OPENAI_STT_API_VERSION": "obsolete-version",
        }
        for value in (None, "", "   "):
            with (
                self.subTest(value=value),
                patch.dict("os.environ", settings, clear=True),
                patch.object(main.openai, "STT"),
                patch.object(main.openai, "LLM"),
            ):
                if value is not None:
                    main.os.environ["OPENAI_API_VERSION"] = value
                with self.assertRaisesRegex(ValueError, "OPENAI_API_VERSION"):
                    await main.entrypoint(context)

    def test_missing_or_blank_azure_setting_is_rejected(self):
        for value in (None, "", "   "):
            with self.subTest(value=value), patch.dict("os.environ", {}, clear=True):
                if value is not None:
                    with patch.dict("os.environ", {"AZURE_OPENAI_ENDPOINT": value}):
                        with self.assertRaisesRegex(ValueError, "AZURE_OPENAI_ENDPOINT"):
                            main.required_env("AZURE_OPENAI_ENDPOINT")
                else:
                    with self.assertRaisesRegex(ValueError, "AZURE_OPENAI_ENDPOINT"):
                        main.required_env("AZURE_OPENAI_ENDPOINT")


if __name__ == "__main__":
    unittest.main()
