import React, { useState } from 'react';
import { createRoot } from 'react-dom/client';
import { LiveKitRoom, VideoConference, RoomAudioRenderer } from '@livekit/components-react';
import '@livekit/components-styles';
import './style.css';

function App() {
  const [name, setName] = useState('');
  const [room, setRoom] = useState('example-room');
  const [connection, setConnection] = useState(null);
  const [error, setError] = useState('');
  const [connecting, setConnecting] = useState(false);

  async function join(event) {
    event.preventDefault();
    setError('');
    setConnecting(true);
    try {
      const response = await fetch('/api/livekit/token', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ room, name }),
      });
      if (!response.ok) {
        throw new Error(`Could not request a room token (HTTP ${response.status}).`);
      }
      const details = await response.json();
      if (!details.serverUrl || !details.participantToken) {
        throw new Error('The API returned incomplete connection details.');
      }
      setConnection(details);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Unable to join the room.');
    } finally {
      setConnecting(false);
    }
  }

  if (connection) {
    return (
      <LiveKitRoom
        serverUrl={connection.serverUrl}
        token={connection.participantToken}
        connect
        audio
        video={false}
        data-lk-theme="default"
        onDisconnected={() => setConnection(null)}
        onError={(err) => setError(err.message)}
      >
        {error && <div role="alert" className="room-error">{error}</div>}
        <VideoConference />
        <RoomAudioRenderer />
      </LiveKitRoom>
    );
  }

  return (
    <main className="join-page">
      <form onSubmit={join} className="join-form">
        <p className="eyebrow">Aspire + LiveKit</p>
        <h1>Join a room</h1>
        <p>Connect with another participant or an enabled voice agent.</p>
        <label>
          Your name
          <input value={name} onChange={(event) => setName(event.target.value)} maxLength={128} required />
        </label>
        <label>
          Room name
          <input value={room} onChange={(event) => setRoom(event.target.value)} maxLength={128} required />
        </label>
        {error && <p role="alert" className="error">{error}</p>}
        <button disabled={connecting} type="submit">{connecting ? 'Connecting…' : 'Join room'}</button>
      </form>
    </main>
  );
}

createRoot(document.getElementById('root')).render(<App />);
