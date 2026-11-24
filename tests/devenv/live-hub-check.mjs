// F-026: follows a connection over the live hub through the web dev server's proxy, as the browser does, and
// waits for one dataChanged message for it. Used by dev-stack-check.sh; runs on Node's built-in fetch and
// WebSocket, with no packages.
//
//   node tests/devenv/live-hub-check.mjs <web origin> <connection id> [cookie header]
//
// Exit 0 when a dataChanged message for the connection arrives within 90 seconds.

const [origin, connectionId, cookie] = process.argv.slice(2);
if (!origin || !connectionId) {
  console.error('usage: live-hub-check.mjs <web origin> <connection id> [cookie header]');
  process.exit(2);
}
const separator = '\u001e';
const cookieHeaders = cookie ? { cookie } : {};

const negotiation = await fetch(`${origin}/hubs/live/negotiate?negotiateVersion=1`, {
  method: 'POST',
  headers: { 'X-AdoPulse-Request': '1', ...cookieHeaders },
});
if (negotiation.status !== 200) {
  console.error(`     negotiate returned ${negotiation.status}: ${await negotiation.text()}`);
  process.exit(1);
}
const { connectionToken, availableTransports } = await negotiation.json();
if (!availableTransports.some((transport) => transport.transport === 'WebSockets')) {
  console.error('     the hub does not offer WebSockets');
  process.exit(1);
}

const socketUrl = `${origin.replace(/^http/, 'ws')}/hubs/live?id=${encodeURIComponent(connectionToken)}`;
const socket = new WebSocket(socketUrl, cookie ? { headers: cookieHeaders } : undefined);
const send = (message) => socket.send(JSON.stringify(message) + separator);
const timeout = setTimeout(() => {
  console.error('     no dataChanged message for the connection within 90 seconds');
  process.exit(1);
}, 90_000);

let pending = '';
socket.addEventListener('open', () => send({ protocol: 'json', version: 1 }));
socket.addEventListener('error', () => {
  console.error('     the WebSocket through the proxy failed');
  process.exit(1);
});
socket.addEventListener('message', (event) => {
  pending += String(event.data);
  let end;
  while ((end = pending.indexOf(separator)) >= 0) {
    const message = JSON.parse(pending.slice(0, end));
    pending = pending.slice(end + 1);
    if (message.error) {
      // A failed handshake, a refused Join (its completion), or a close with an error.
      console.error(`     hub error: ${message.error}`);
      process.exit(1);
    }
    if (message.type === undefined) {
      // The handshake answer: follow the connection.
      send({ type: 1, invocationId: 'join', target: 'Join', arguments: [connectionId] });
    } else if (message.type === 1 && message.target === 'dataChanged') {
      const [change] = message.arguments;
      if (change.connectionId === connectionId && change.job && change.collection && change.finishedAt) {
        clearTimeout(timeout);
        socket.close();
        process.exit(0);
      }
    }
  }
});
