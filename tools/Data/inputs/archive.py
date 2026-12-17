"""Read length-delimited protobuf fields without reserializing their contents."""
from typing import NamedTuple


def varint(data, pos):
    result = 0
    for shift in range(0, 70, 7):
        if pos >= len(data):
            break
        value = data[pos]
        pos += 1
        result |= (value & 127) << shift
        if value < 128:
            return result, pos
    raise ValueError("invalid varint")


def fields(data):
    pos = 0
    while pos < len(data):
        tag, pos = varint(data, pos)
        number, wire = divmod(tag, 8)
        if number == 0:
            raise ValueError("invalid field")
        if wire == 0:
            value, pos = varint(data, pos)
        else:
            if wire == 2:
                length, pos = varint(data, pos)
            elif wire in (1, 5):
                length = 8 if wire == 1 else 4
            else:
                raise ValueError("unexpected wire type")
            if length > len(data)-pos:
                raise ValueError("incomplete field")
            value = data[pos:pos+length]
            pos += length
        yield number, wire, value

def uint(value):
    out = bytearray()
    while value >= 128:
        out.append(128 | (value & 127))
        value >>= 7
    out.append(value)
    return bytes(out)


def number(key, value):
    return uint(key << 3) + uint(value)


def message(key, value):
    return uint((key << 3) | 2) + uint(len(value)) + value


def values(data, field):
    return [value for key, wire, value in fields(data) if key == field]


def only(data, field):
    items = values(data, field)
    if len(items) != 1:
        raise ValueError(f"expected exactly one field {field}")
    return items[0]


SERVER_GRAPH = number(2, 5)
CLIENT_GRAPH = number(2, 1) + number(3, 3)
SCRIPT = number(2, 30)
SIGNAL = number(2, 300) + number(3, 1)


class GraphFormat(NamedTuple):
    group: bytes
    category: int  # GIL folder category, independent of the GIA document category
    page: int
    gia: int

    @property
    def resource_type(self):
        return only(self.group, 2), next(iter(values(self.group, 3)), 0)


# A class graph has family 20004. Do not retag its server node definitions (20000).
GRAPH_FORMATS = {
    20000: GraphFormat(SERVER_GRAPH, 4, 800, 9),
    20001: GraphFormat(CLIENT_GRAPH, 13, 2100, 10),
    20002: GraphFormat(CLIENT_GRAPH, 14, 2200, 11),
    20003: GraphFormat(SERVER_GRAPH, 15, 2300, 22),
    20004: GraphFormat(SERVER_GRAPH, 16, 2400, 23),
    20005: GraphFormat(SERVER_GRAPH, 20, 4300, 46),
    20007: GraphFormat(CLIENT_GRAPH, 58, 6600, 51),
    20008: GraphFormat(CLIENT_GRAPH, 59, 6700, 52),
    20009: GraphFormat(CLIENT_GRAPH, 60, 6800, 53),
}
GRAPH_GROUP = {family: fmt.group for family, fmt in GRAPH_FORMATS.items()}
# Singleton signal document key observed in both 7.2 full snapshots.
SIGNAL_DOCUMENT_ID = 0x40000001


def append_resource(groups, kind, resource_id, payload_field, record):
    key = kind + number(4, resource_id)
    document = message(1, key) + message(payload_field, message(1, record))
    groups.setdefault(kind, []).append((key, document))


def graph_packets(path):
    data = path.read_bytes()
    if len(data) < 24 or int.from_bytes(data[16:20], "big") != len(data)-24:
        raise ValueError("unsupported GIL container")
    sections = {key: value for key, wire, value in fields(data[20:-4])
                if wire == 2 and key in (6, 10, 15, 50)}
    packets = [(1010, message(1, directory) + number(2, 5))
               for directory in values(sections.get(6, b""), 1)]
    graph_section = sections.get(10, b"")
    groups = {}
    for graph in values(graph_section, 1) + values(graph_section, 4):
        identifier = only(only(graph, 1), 1)
        kind = GRAPH_GROUP.get(only(identifier, 2))
        if kind is not None:
            append_resource(groups, kind, only(identifier, 5), 20, graph)
    for asset in values(sections.get(15, b""), 1):
        if values(asset, 2) == [4]:
            append_resource(groups, number(2, 1) + number(3, 3), only(asset, 1), 14, asset)
    for script in values(sections.get(50, b""), 1):
        append_resource(groups, SCRIPT, only(script, 1), 30, script)
    for signal in values(graph_section, 5):
        append_resource(groups, SIGNAL, SIGNAL_DOCUMENT_ID, 24, signal)

    snapshot = bytearray()
    for kind, entries in groups.items():
        keys = b"".join(message(2, key) for key, _ in entries)
        docs = b"".join(message(3, document) for _, document in entries)
        snapshot.extend(message(1, message(1, kind) + keys + docs))
    if snapshot:
        packets.append((1017, bytes(snapshot) + message(2, number(3, 1))))
    return packets
