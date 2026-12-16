import unittest
from types import SimpleNamespace
from unittest.mock import AsyncMock, MagicMock, patch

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
            "AZURE_OPENAI_ENDPOINT": "https://example.openai.azure.com/",
            "OPENAI_API_VERSION": "2024-10-21",
            "AZURE_OPENAI_API_KEY": "test-key",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_TTS_DEPLOYMENT": "speech-output",
        }

        with (
            patch.dict("os.environ", settings, clear=True),
            patch.object(main.openai.STT, "with_azure") as stt,
            patch.object(main.openai.TTS, "with_azure") as tts,
            patch.object(main.openai.LLM, "with_azure") as llm,
            patch.object(main, "AgentSession", return_value=session),
            patch.object(main, "Agent"),
        ):
            await main.entrypoint(context)

        llm.assert_called_once_with(
            azure_deployment="deployment",
            azure_endpoint="https://example.openai.azure.com/",
            api_version="2024-10-21",
            api_key="test-key",
        )
        stt.assert_called_once_with(
            model="gpt-4o-mini-transcribe",
            azure_deployment="speech-input",
            azure_endpoint="https://example.openai.azure.com/",
            api_version="2024-10-21",
            api_key="test-key",
        )
        tts.assert_called_once_with(
            model="gpt-4o-mini-tts",
            azure_deployment="speech-output",
            azure_endpoint="https://example.openai.azure.com/",
            api_version="2024-10-21",
            api_key="test-key",
        )
        session.start.assert_awaited_once()

    async def test_agent_requires_shared_api_version(self):
        context = SimpleNamespace(
            room=SimpleNamespace(name="test-room"),
            connect=AsyncMock(),
            proc=SimpleNamespace(userdata={"vad": object()}),
        )
        settings = {
            "AZURE_OPENAI_ENDPOINT": "https://example.openai.azure.com/",
            "AZURE_OPENAI_STT_DEPLOYMENT": "speech-input",
            "AZURE_OPENAI_STT_API_VERSION": "obsolete-version",
        }
        for value in (None, "", "   "):
            with self.subTest(value=value), patch.dict("os.environ", settings, clear=True):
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
