import assert from 'node:assert/strict';
import { afterEach, mock, test } from 'node:test';
import { initializeLogger, llm, voice } from '@livekit/agents';
import * as openai from '@livekit/agents-plugin-openai';
import { AudioFrame } from '@livekit/rtc-node';
import agentDefinition from './agent.js';

initializeLogger({ pretty: false, level: 'error' });

const originalFetch = globalThis.fetch;
const settings = {
  AZURE_OPENAI_DEPLOYMENT: 'custom-deployment',
  AZURE_OPENAI_ENDPOINT: 'https://example.openai.azure.com/',
  OPENAI_API_VERSION: '2024-10-21',
  AZURE_OPENAI_API_KEY: 'test-key',
  AZURE_OPENAI_STT_DEPLOYMENT: 'speech-input',
  AZURE_OPENAI_STT_API_VERSION: 'ignored-stt-version',
  AZURE_OPENAI_TTS_DEPLOYMENT: 'speech-output',
  AZURE_OPENAI_TTS_API_VERSION: 'ignored-tts-version',
};
const originalEnv = Object.fromEntries(
  Object.keys(settings).map((key) => [key, process.env[key]]),
);

afterEach(() => {
  globalThis.fetch = originalFetch;
  for (const [key, value] of Object.entries(originalEnv)) {
    if (value === undefined) delete process.env[key];
    else process.env[key] = value;
  }
});

async function createSession(): Promise<voice.AgentSession> {
  let session: voice.AgentSession | undefined;
  const start = mock.method(voice.AgentSession.prototype, 'start', async function (this: voice.AgentSession) {
    session = this;
  });
  const reply = mock.method(voice.AgentSession.prototype, 'generateReply', () => undefined);
  const prewarm = mock.method(openai.LLM.prototype, 'prewarm', () => undefined);
  try {
    await agentDefinition.entry({
      room: { name: 'test-room' },
      proc: { userData: { vad: {} } },
      connect: async () => {},
    } as Parameters<typeof agentDefinition.entry>[0]);
  } finally {
    start.mock.restore();
    reply.mock.restore();
    prewarm.mock.restore();
  }
  assert.ok(session);
  return session;
}

test('routes chat requests to the configured Azure v1 deployment', async () => {
  Object.assign(process.env, settings);
  let requestUrl = '';
  let requestHeaders = new Headers();
  let requestBody = '';
  globalThis.fetch = async (input, init) => {
    requestUrl = String(input);
    requestHeaders = new Headers(init?.headers);
    requestBody = String(init?.body);
    return new Response('data: [DONE]\n\n', {
      status: 200,
      headers: { 'content-type': 'text/event-stream' },
    });
  };

  for (const endpoint of [
    'https://example.openai.azure.com/',
    'https://example.openai.azure.com/openai/v1',
    'https://example.openai.azure.com/openai/v1/',
  ]) {
    process.env.AZURE_OPENAI_ENDPOINT = endpoint;
    const chatCtx = llm.ChatContext.empty();
    chatCtx.addMessage({ role: 'user', content: 'Hello' });
    const session = await createSession();
    assert.ok(session.llm instanceof openai.LLM);
    for await (const _chunk of session.llm.chat({ chatCtx })) {
      // Consume the stream to send the request.
    }

    const url = new URL(requestUrl);
    assert.equal(url.origin, 'https://example.openai.azure.com');
    assert.equal(url.pathname, '/openai/v1/chat/completions');
    assert.equal(url.searchParams.has('api-version'), false);
    assert.equal(requestHeaders.get('authorization'), 'Bearer test-key');
    assert.equal(JSON.parse(requestBody).model, 'custom-deployment');
  }
});

test('rejects a missing or blank Azure setting', async () => {
  for (const key of ['AZURE_OPENAI_DEPLOYMENT', 'OPENAI_API_VERSION']) {
    Object.assign(process.env, settings);
    for (const value of ['', '   ']) {
      process.env[key] = value;
      await assert.rejects(createSession(), new RegExp(`${key} must be configured`));
    }
    delete process.env[key];
    await assert.rejects(createSession(), new RegExp(`${key} must be configured`));
  }
});

test('routes speech requests to their respective Azure deployments', async () => {
  Object.assign(process.env, settings);
  process.env.AZURE_OPENAI_ENDPOINT = 'https://example.openai.azure.com/openai/v1/';
  const requests: { url: URL; headers: Headers; model?: FormDataEntryValue | null }[] = [];
  globalThis.fetch = async (input, init) => {
    const url = new URL(String(input));
    if (url.protocol === 'data:') return originalFetch(input, init);
    const headers = new Headers(init?.headers);
    if (url.pathname.endsWith('/audio/transcriptions')) {
      const body = await new Response(init?.body, { headers }).formData();
      requests.push({ url, headers, model: body.get('model') });
      return Response.json({ text: 'Hello' });
    }
    requests.push({ url, headers });
    return new Response(new Uint8Array(4800), {
      headers: { 'content-type': 'audio/pcm' },
    });
  };

  const session = await createSession();
  const speechToText = session.stt;
  assert.ok(speechToText instanceof openai.STT);
  const transcript = await speechToText.recognize(new AudioFrame(new Int16Array(1600), 16000, 1, 1600));
  assert.equal(transcript.alternatives?.[0]?.text, 'Hello');

  const textToSpeech = session.tts;
  assert.ok(textToSpeech instanceof openai.TTS);
  let audioFrames = 0;
  for await (const _chunk of textToSpeech.synthesize('Hello')) audioFrames++;
  assert.ok(audioFrames > 0);
  await textToSpeech.close();

  assert.deepEqual(requests.map(({ url, headers, model }) => [
    url.origin, url.pathname, url.searchParams.get('api-version'),
    headers.get('api-key'), headers.get('authorization'), model,
  ]), [
    ['https://example.openai.azure.com', '/openai/v1/audio/transcriptions', null, null, 'Bearer test-key', 'speech-input'],
    ['https://example.openai.azure.com', '/openai/deployments/speech-output/audio/speech', '2024-10-21', 'test-key', null, undefined],
  ]);
});

test('requires a deployment for each speech service and a TTS API version', async () => {
  for (const key of [
    'AZURE_OPENAI_STT_DEPLOYMENT',
    'AZURE_OPENAI_TTS_DEPLOYMENT',
    'OPENAI_API_VERSION',
  ]) {
    Object.assign(process.env, settings);
    delete process.env[key];
    await assert.rejects(createSession(), new RegExp(key));
  }
});
