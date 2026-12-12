"""模拟 obs-websocket 5.x 服务端，只用于本地验证客户端协议，不产生真实录制。

用法：python tests/mock_obs_server.py [端口] [密码]
"""
import base64
import hashlib
import json
import socket
import struct
import sys
import threading

GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"
CHALLENGE = "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY="
SALT = "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI="


def sha256_b64(value):
    return base64.b64encode(hashlib.sha256(value.encode()).digest()).decode()


def expected_auth(password):
    return sha256_b64(sha256_b64(password + SALT) + CHALLENGE)


def read_exact(conn, count):
    data = b""
    while len(data) < count:
        chunk = conn.recv(count - len(data))
        if not chunk:
            raise ConnectionError("closed")
        data += chunk
    return data


def read_frame(conn):
    header = read_exact(conn, 2)
    opcode = header[0] & 0x0F
    masked = header[1] & 0x80
    length = header[1] & 0x7F
    if length == 126:
        length = struct.unpack(">H", read_exact(conn, 2))[0]
    elif length == 127:
        length = struct.unpack(">Q", read_exact(conn, 8))[0]
    mask = read_exact(conn, 4) if masked else b"\x00\x00\x00\x00"
    payload = bytearray(read_exact(conn, length))
    for i in range(length):
        payload[i] ^= mask[i % 4]
    return opcode, bytes(payload)


def send_frame(conn, payload, opcode=1):
    if isinstance(payload, str):
        payload = payload.encode()
    header = bytearray([0x80 | opcode])
    if len(payload) < 126:
        header.append(len(payload))
    elif len(payload) < 65536:
        header.append(126)
        header += struct.pack(">H", len(payload))
    else:
        header.append(127)
        header += struct.pack(">Q", len(payload))
    conn.sendall(bytes(header) + payload)


def send_json(conn, value):
    send_frame(conn, json.dumps(value))


class Session:
    def __init__(self, conn):
        self.conn = conn
        self.scene = "场景"
        self.inputs = {}
        self.recording = False
        self.directory = ""
        self.stopped_path = ""

    def event(self, name, data):
        send_json(self.conn, {"op": 5, "d": {"eventType": name, "eventInt": 0, "eventData": data}})

    def reply(self, request, data=None, ok=True, comment="", code=100):
        body = {"requestType": request.get("requestType"), "requestId": request.get("requestId")}
        body["requestStatus"] = {"result": ok, "code": code, "comment": comment}
        if data is not None:
            body["responseData"] = data
        send_json(self.conn, {"op": 7, "d": body})

    def handle(self, message):
        operation = message.get("op")
        data = message.get("d") or {}
        if operation != 6:
            return
        name = data.get("requestType")
        payload = data.get("requestData") or {}
        print("request", name, json.dumps(payload, ensure_ascii=False), flush=True)
        if name == "GetVersion":
            self.reply(data, {"obsStudioVersion": "32.2.2", "obsWebSocketVersion": "5.5.2", "rpcVersion": 1,
                              "availableRequests": ["GetVersion", "SetRecordDirectory", "StartRecord", "StopRecord"]})
        elif name == "GetSceneList":
            self.reply(data, {"currentProgramSceneName": self.scene,
                              "scenes": [{"sceneName": self.scene, "sceneIndex": 0}]})
        elif name == "CreateScene":
            self.scene = payload.get("sceneName", self.scene)
            self.reply(data, {})
        elif name == "SetCurrentProgramScene":
            self.scene = payload.get("sceneName", self.scene)
            self.reply(data, {})
        elif name == "GetInputList":
            self.reply(data, {"inputs": [{"inputName": key, "inputKind": value} for key, value in self.inputs.items()]})
        elif name == "CreateInput":
            self.inputs[payload.get("inputName")] = payload.get("inputKind")
            self.reply(data, {"sceneItemId": 1})
        elif name == "GetInputPropertiesListPropertyItems":
            self.reply(data, {"propertyItems": [
                {"itemName": "显示器 1：1920x1080 @ 0,0", "itemValue": "\\\\?\\DISPLAY#MONITOR1", "itemEnabled": True},
                {"itemName": "显示器 2：2560x1440 @ 1920,0", "itemValue": "\\\\?\\DISPLAY#MONITOR2", "itemEnabled": True}]})
        elif name == "SetInputSettings":
            self.reply(data, {})
        elif name == "SetRecordDirectory":
            self.directory = payload.get("recordDirectory", "")
            self.reply(data, {})
        elif name == "GetRecordStatus":
            self.reply(data, {"outputActive": self.recording, "outputPaused": False,
                              "outputTimecode": "00:00:01.200", "outputDuration": 1200, "outputBytes": 4096})
        elif name == "StartRecord":
            if self.recording:
                self.reply(data, ok=False, comment="输出已在运行", code=500)
            else:
                self.recording = True
                self.reply(data, {})
                self.event("RecordStateChanged", {"outputActive": True, "outputState": "OBS_WEBSOCKET_OUTPUT_STARTED", "outputPath": None})
        elif name == "StopRecord":
            self.recording = False
            self.stopped_path = self.directory + ("\\" if self.directory else "") + "2026-10-19-模拟录制.mkv"
            self.reply(data, {"outputPath": self.stopped_path})
            self.event("RecordStateChanged", {"outputActive": False, "outputState": "OBS_WEBSOCKET_OUTPUT_STOPPED", "outputPath": self.stopped_path})
        elif name == "Quit":
            self.reply(data, {})
            raise ConnectionError("quit")
        else:
            self.reply(data, ok=False, comment="模拟服务端不支持该请求", code=204)


def serve(port, password):
    server = socket.socket()
    server.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    server.bind(("127.0.0.1", port))
    server.listen(1)
    print("mock obs-websocket listening on", port, flush=True)
    while True:
        conn, _ = server.accept()
        threading.Thread(target=handle_client, args=(conn, password), daemon=True).start()


def handle_client(conn, password):
    try:
        request = b""
        while b"\r\n\r\n" not in request:
            request += conn.recv(4096)
        headers = {}
        for line in request.decode("latin-1").split("\r\n")[1:]:
            if ":" in line:
                key, value = line.split(":", 1)
                headers[key.strip().lower()] = value.strip()
        accept = base64.b64encode(hashlib.sha1((headers["sec-websocket-key"] + GUID).encode()).digest()).decode()
        conn.sendall(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                      "Sec-WebSocket-Accept: " + accept + "\r\n\r\n").encode())
        send_json(conn, {"op": 0, "d": {"obsStudioVersion": "32.2.2", "obsWebSocketVersion": "5.5.2", "rpcVersion": 1,
                                        "authentication": {"challenge": CHALLENGE, "salt": SALT}}})
        session = Session(conn)
        while True:
            opcode, payload = read_frame(conn)
            if opcode == 8:
                return
            if opcode != 1:
                continue
            message = json.loads(payload.decode())
            if message.get("op") == 1:
                data = message.get("d") or {}
                if password and data.get("authentication") != expected_auth(password):
                    print("auth rejected:", data.get("authentication"), flush=True)
                    send_frame(conn, struct.pack(">H", 4009) + b"auth failed", opcode=8)
                    return
                print("identified rpc", data.get("rpcVersion"), flush=True)
                send_json(conn, {"op": 2, "d": {"negotiatedRpcVersion": 1}})
                continue
            session.handle(message)
    except ConnectionError as error:
        print("connection closed:", error, flush=True)
    except Exception as error:
        print("session error:", type(error).__name__, error, flush=True)
    finally:
        conn.close()


if __name__ == "__main__":
    serve(int(sys.argv[1]) if len(sys.argv) > 1 else 4457, sys.argv[2] if len(sys.argv) > 2 else "")
