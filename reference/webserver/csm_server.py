import base64
import hashlib
import json
import socket
import threading


HOST = "127.0.0.1"
PORT = 8765
COMPAT_PORT = 5051
RS = "\x1e"


def frame(payload, opcode=1):
    data = payload if isinstance(payload, bytes) else payload.encode("utf-8")
    size = len(data)
    header = bytearray([0x80 | opcode])
    if size < 126:
        header.append(size)
    elif size <= 0xffff:
        header.append(126)
        header.extend(size.to_bytes(2, "big"))
    else:
        header.append(127)
        header.extend(size.to_bytes(8, "big"))
    return bytes(header) + data


def read_exact(sock, size):
    data = b""
    while len(data) < size:
        chunk = sock.recv(size - len(data))
        if not chunk:
            raise ConnectionError("disconnected")
        data += chunk
    return data


def read_frame(sock):
    first, second = read_exact(sock, 2)
    opcode = first & 0x0f
    size = second & 0x7f
    if size == 126:
        size = int.from_bytes(read_exact(sock, 2), "big")
    elif size == 127:
        size = int.from_bytes(read_exact(sock, 8), "big")
    mask = read_exact(sock, 4) if second & 0x80 else None
    payload = bytearray(read_exact(sock, size))
    if mask:
        for index in range(size):
            payload[index] ^= mask[index % 4]
    return opcode, bytes(payload)


def send_json(sock, value):
    sock.sendall(frame(json.dumps(value, separators=(",", ":")) + RS))


def log(message):
    print("[csm] " + message, flush=True)


def handle(sock, address):
    try:
        request = b""
        while b"\r\n\r\n" not in request:
            request += sock.recv(4096)
            if not request or len(request) > 65536:
                return
        header_text = request.decode("iso-8859-1")
        head, remainder = header_text.split("\r\n\r\n", 1)
        lines = head.split("\r\n")
        headers = {}
        for line in lines[1:]:
            if ":" in line:
                name, value = line.split(":", 1)
                headers[name.lower().strip()] = value.strip()
        log("%s %s from %s" % (lines[0], headers, address))

        upgrade = headers.get("upgrade", "").lower()
        key = headers.get("sec-websocket-key")
        if upgrade == "websocket" and key:
            accept = base64.b64encode(
                hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()
            ).decode()
            sock.sendall(("HTTP/1.1 101 Switching Protocols\r\n"
                          "Upgrade: websocket\r\n"
                          "Connection: Upgrade\r\n"
                          "Sec-WebSocket-Accept: %s\r\n\r\n" % accept).encode())
            buffered = ""
            while True:
                opcode, payload = read_frame(sock)
                if opcode == 8:
                    return
                if opcode == 9:
                    sock.sendall(frame(payload, 10))
                    continue
                if opcode != 1:
                    continue
                buffered += payload.decode("utf-8")
                while RS in buffered:
                    raw, buffered = buffered.split(RS, 1)
                    if not raw:
                        continue
                    log("frame: " + raw)
                    message = json.loads(raw)
                    if "protocol" in message:
                        send_json(sock, {})
                    elif message.get("type") == 6:
                        send_json(sock, {"type": 6})
                    elif message.get("type") == 1:
                        target = message.get("target")
                        arguments = message.get("arguments", [])
                        log("RPC target=%r arguments=%r" % (target, arguments))
                        if message.get("invocationId") is not None:
                            send_json(sock, {
                                "type": 3,
                                "invocationId": message["invocationId"],
                                "result": {"status": "Ok"}
                            })
        else:
            body = b"{}"
            sock.sendall(
                b"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\n"
                + (b"Content-Length: " + str(len(body)).encode() + b"\r\n"
                   b"Connection: close\r\n\r\n" + body)
            )
    except (ConnectionError, OSError, ValueError, json.JSONDecodeError) as error:
        log("connection closed: %s" % error)
    finally:
        try:
            sock.close()
        except OSError:
            pass


def serve(port):
    server = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind((HOST, port))
    server.listen(64)
    log("listening on %s:%d" % (HOST, port))
    while True:
        sock, address = server.accept()
        threading.Thread(target=handle, args=(sock, address), daemon=True).start()


def main():
    # 0.735 uses the public CSM proxy on 8765, while the local client build
    # also attempts its CSM websocket on localhost:5051 during startup.
    # Serve both ports from the same compatibility implementation.
    for port in (PORT, COMPAT_PORT):
        threading.Thread(target=serve, args=(port,), daemon=True).start()
    threading.Event().wait()


if __name__ == "__main__":
    main()
