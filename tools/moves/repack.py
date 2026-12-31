"""Rewrites an asset bundle from a current Unity editor so that the older players of the games read it.

Two layers are brought down. The container becomes UnityFS 6, uncompressed, which every player since Unity 5.3
opens. The file inside becomes serialized file version 21, the one Unity 2019.4 writes: its type descriptions are
written out in full, where the current format shares parts of them between types. The objects themselves are
not touched: each player reads them through the type descriptions that travel with the file.

Needs UnityPy (pip install UnityPy) for the file inside.
usage: repack.py <bundle from the editor> <bundle to write>"""
import io
import os
import struct
import sys

SERIALIZED = 21
ENGINE = '2019.4.0f1'


def lz4(src, size):
    out = bytearray()
    i = 0
    while i < len(src):
        token = src[i]; i += 1
        run = token >> 4
        if run == 15:
            while True:
                more = src[i]; i += 1; run += more
                if more != 255: break
        out += src[i:i + run]; i += run
        if i >= len(src): break
        back = src[i] | src[i + 1] << 8; i += 2
        match = token & 15
        if match == 15:
            while True:
                more = src[i]; i += 1; match += more
                if more != 255: break
        start = len(out) - back
        for k in range(match + 4): out.append(out[start + k])
    if len(out) != size: raise ValueError('block of %d bytes, expected %d' % (len(out), size))
    return bytes(out)


def unpack(kind, data, size):
    if kind == 0: return data
    if kind in (2, 3): return lz4(data, size)
    raise ValueError('compression %d is not handled; build with chunk compression' % kind)


def read(path):
    """The files inside a bundle, as (name, flags, bytes)."""
    b = open(path, 'rb').read()

    def text(i):
        j = b.index(b'\0', i)
        return b[i:j].decode(), j + 1

    sign, i = text(0)
    if sign != 'UnityFS': raise ValueError('not a UnityFS bundle')
    version, = struct.unpack_from('>I', b, i); i += 4
    _, i = text(i)
    engine, i = text(i)
    _, packed, plain, flags = struct.unpack_from('>QIII', b, i); i += 20
    if version >= 7: i = (i + 15) // 16 * 16
    if flags & 0x80: raise ValueError('block list at the end of the file is not handled')
    info = unpack(flags & 0x3f, b[i:i + packed], plain)
    i += packed
    if flags & 0x200: i = (i + 15) // 16 * 16
    p = 16
    count, = struct.unpack_from('>I', info, p); p += 4
    data = bytearray()
    for _ in range(count):
        size, stored, kind = struct.unpack_from('>IIH', info, p); p += 10
        at = len(data) and None
        if version >= 9:
            at, = struct.unpack_from('>Q', info, p); p += 8  # where the block is stored, from the first
        else:
            at = getattr(read, 'next', 0)
        data += unpack(kind & 0x3f, b[i + at:i + at + stored], size)
        read.next = at + stored
    files = []
    count, = struct.unpack_from('>I', info, p); p += 4
    for _ in range(count):
        offset, size, kind = struct.unpack_from('>QQI', info, p); p += 20
        j = info.index(b'\0', p)
        files.append((info[p:j].decode(), kind, bytes(data[offset:offset + size])))
        p = j + 1
    return engine, version, files


def older(content):
    """A serialized file rewritten in the 2019.4 layout."""
    import UnityPy
    from UnityPy.helpers.TypeTreeNode import TypeTreeNode

    def whole(node, level, count):
        index = count[0]
        count[0] += 1
        shared = node.m_TypeFlags & 32
        return TypeTreeNode(
            m_Level=level, m_Type=node.m_Type, m_Name=node.m_Name, m_ByteSize=node.m_ByteSize, m_Version=node.m_Version,
            m_Children=[whole(child, level + 1, count) for child in node.m_Children], m_TypeFlags=node.m_TypeFlags & ~32,
            m_VariableCount=node.m_VariableCount, m_Index=index, m_MetaFlag=node.m_MetaFlag,
            m_RefTypeHash=0 if shared else node.m_RefTypeHash)

    def objects(file):
        return {o.path_id: repr(o.read_typetree()) for o in file.objects.values()}

    file = UnityPy.load(io.BytesIO(content)).file
    if file.header.version <= SERIALIZED: return content
    before = objects(file)
    for kind in file.types: kind.node = whole(kind.node, 0, [0])
    file.header.version = SERIALIZED
    file.unity_version = ENGINE
    result = file.save()
    if objects(UnityPy.load(io.BytesIO(result)).file) != before: raise ValueError('the rewritten file does not read back the same')
    return result


def write(path, files):
    data = b''.join(f[2] for f in files)
    info = bytes(16) + struct.pack('>I', 1) + struct.pack('>IIH', len(data), len(data), 0x40)
    info += struct.pack('>I', len(files))
    offset = 0
    for name, kind, content in files:
        info += struct.pack('>QQI', offset, len(content), kind) + name.encode() + b'\0'
        offset += len(content)
    head = b'UnityFS\0' + struct.pack('>I', 6) + b'5.x.x\0' + ENGINE.encode() + b'\0'
    total = len(head) + 20 + len(info) + len(data)
    with open(path, 'wb') as f:
        f.write(head + struct.pack('>QIII', total, len(info), len(info), 0x40) + info + data)


if __name__ == '__main__':
    engine, version, files = read(sys.argv[1])
    lowered = [(name, kind, older(content) if kind & 4 else content) for name, kind, content in files]
    write(sys.argv[2], lowered)
    for (name, _, was), (_, _, now) in zip(files, lowered):
        print('%s: serialized file version %d -> %d, %d bytes' % (name, struct.unpack_from('>I', was, 8)[0], struct.unpack_from('>I', now, 8)[0], len(now)))
    print('from Unity %s, container %d -> 6' % (engine, version))
    # UnityPy's native part can fall over while Python shuts down, after everything is written.
    sys.stdout.flush()
    os._exit(0)
