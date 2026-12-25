"""Convert Unity 5.5 shader data using PortMaster Unity's DXBC translator."""

import struct
from contextlib import contextmanager

from pmunity.shaders import dxbc


SERIALIZER = 201608170


def legacy_bindings(data):
    """5.5 writes neither struct counts nor a separate texture sampler word."""
    reader = dxbc._Reader(data)
    try:
        source_map = reader.i32()
        channels = [(reader.i32(), reader.i32()) for _ in range(reader.count(64))]
        buffers = []
        for _ in range(reader.count(256)):
            name, size = reader.string(), reader.i32()
            buffers.append(dxbc.ConstantBuffer(name, size, dxbc._params(reader)))
        bindings = []
        for _ in range(reader.count(256)):
            name, kind, index, value = reader.string(), reader.i32(), reader.i32(), reader.i32()
            if kind == dxbc.Binding.KIND_TEXTURE:
                extra = [value & 255, value >> 8]
            elif kind in (dxbc.Binding.KIND_CBUFFER, dxbc.Binding.KIND_SAMPLER):
                extra = [value]
            else:
                raise dxbc.Unsupported(f'Unity 5.5 binding {name!r}: unexpected kind {kind}')
            bindings.append(dxbc.Binding(name, kind, index, extra))
    except (struct.error, ValueError, UnicodeDecodeError) as error:
        raise dxbc.Unsupported(f'Unity 5.5 binding layout: {error}') from error
    if reader.p != len(data):
        raise dxbc.Unsupported(f'Unity 5.5 binding layout: {len(data) - reader.p} unread bytes')
    return dxbc.Bindings(source_map, channels, buffers, bindings)


@contextmanager
def enable():
    """Keep the legacy format local to this game's conversion."""
    parse = dxbc.Bindings.parse
    descriptor = dxbc.Bindings.__dict__['parse']
    versions, unity_line, gl_rest = dxbc.SERIALIZERS, dxbc.unity_line, dxbc.gl_rest

    def parse_legacy(cls, data, serializer=None, typed=False):
        if serializer == SERIALIZER:
            return legacy_bindings(data)
        return parse(data, serializer, typed)

    dxbc.Bindings.parse = classmethod(parse_legacy)
    dxbc.SERIALIZERS = (*versions, SERIALIZER)
    dxbc.unity_line = lambda version: (5, 5) if version == SERIALIZER else unity_line(version)
    # source map, no channels, one empty constant buffer, no bindings
    dxbc.gl_rest = lambda source_map: struct.pack('<7i', source_map, 0, 1, 0, 0, 0, 0)
    try:
        yield
    finally:
        dxbc.Bindings.parse = descriptor
        dxbc.SERIALIZERS, dxbc.unity_line, dxbc.gl_rest = versions, unity_line, gl_rest
