/** The sentence for the reason code the connect route answers, with the target; the general line when it gave none. */
export function connectFailureSentence(code: unknown, target: string): string {
  switch (code) {
    case 'connection-refused': return `The broker at ${target} refused the connection. Check the host name and the port.`;
    case 'host-not-found': return `The host of ${target} was not found. Check the host name.`;
    case 'timeout': return `The broker at ${target} did not answer in time. Check the host name, the port and the network.`;
    case 'tls': return `The TLS handshake with ${target} failed. Check the TLS setting and the port.`;
    case 'credentials-refused': return `The broker at ${target} refused the user name or the password. Check the user name and the password.`;
    default: return 'Check the target, the credentials and the port of this connection.';
  }
}
