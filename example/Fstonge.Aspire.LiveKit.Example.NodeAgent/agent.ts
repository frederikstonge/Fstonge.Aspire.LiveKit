import { fileURLToPath } from 'node:url';
import {
  cli,
  ServerOptions,
  defineAgent,
  initializeLogger,
  log,
  voice,
  type VAD,
} from '@livekit/agents';
import * as openai from '@livekit/agents-plugin-openai';
import * as silero from '@livekit/agents-plugin-silero';
import dotenv from 'dotenv';
import { AzureOpenAI } from 'openai';

type ProcessUserData = {
  vad?: VAD;
};

dotenv.config();
initializeLogger({ pretty: false, level: 'info' });

function requiredEnv(name: string): string {
  const value = process.env[name];
  if (!value?.trim()) {
    throw new Error(`${name} must be configured`);
  }
  return value;
}

function createAzureClient(deployment: string, apiVersion: string, endpoint: string): AzureOpenAI {
  return new AzureOpenAI({
    deployment,
    endpoint,
    apiVersion,
    apiKey: requiredEnv('AZURE_OPENAI_API_KEY'),
    maxRetries: 0,
  });
}

const agentDefinition = defineAgent<ProcessUserData>({
  prewarm: async (proc) => {
    proc.userData.vad = await silero.VAD.load();
  },
  entry: async (ctx) => {
    log().info({ room: ctx.room.name }, 'Node Agent connected to room');
    await ctx.connect();

    const configuredEndpoint = requiredEnv('AZURE_OPENAI_ENDPOINT').replace(/\/+$/, '');
    const endpoint = configuredEndpoint.endsWith('/openai/v1')
      ? `${configuredEndpoint}/`
      : `${configuredEndpoint}/openai/v1/`;
    const llmDeployment = requiredEnv('AZURE_OPENAI_DEPLOYMENT');
    const session = new voice.AgentSession({
      vad: ctx.proc.userData.vad ?? await silero.VAD.load(),
      stt: new openai.STT({
        model: requiredEnv('AZURE_OPENAI_STT_DEPLOYMENT'),
        useRealtime: false,
        apiKey: requiredEnv('AZURE_OPENAI_API_KEY'),
        baseURL: endpoint,
      }),
      llm: new openai.LLM({
        model: llmDeployment,
        baseURL: endpoint,
        apiKey: requiredEnv('AZURE_OPENAI_API_KEY'),
      }),
      tts: new openai.TTS({
        model: 'gpt-4o-mini-tts',
        client: createAzureClient(
          requiredEnv('AZURE_OPENAI_TTS_DEPLOYMENT'),
          requiredEnv('OPENAI_API_VERSION'),
          endpoint.slice(0, -'/openai/v1/'.length),
        ),
      }),
    });

    const agent = new voice.Agent({
      instructions:
        'You are a friendly and helpful voice AI assistant powered by LiveKit and .NET Aspire. ' +
        'Your output will be converted to speech. Keep responses concise, warm, and natural.',
    });

    await session.start({
      agent,
      room: ctx.room,
    });

    await session.generateReply({
      instructions: 'Greet the user and offer your assistance.',
    });
  },
});

export default agentDefinition;

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  cli.runApp(
    new ServerOptions({
      agent: fileURLToPath(import.meta.url),
      agentName: 'node-voice-agent',
    }),
  );
}
