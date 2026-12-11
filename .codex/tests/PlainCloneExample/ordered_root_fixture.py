"""Offline Blood Rage root/recipe fixture. Run with Python 3.10+; no game dependencies.

Pinned client 1.1.13.0-r99712-b17 and server 1.1.15.0-r101082-b2.
ProjectM.Shared.dll SHA-256 (client, server):
13899D328DCC3E5ADEA13272E55686D0D970223D64B4A377F0E9791625D01FCC
91A675AA36EF3D46C77AD8250BC191A8167F74DD0D344FF1DFEE33784C06A120
Root -491593410 presence evidence: 20261020-204032181-client-preload,
server and client lifecycle edits, both applied=2, skipped=0.
"""
from dataclasses import dataclass, replace
from hashlib import sha256
from struct import Struct

# Explicit little-endian fields, without native padding. This is a fixture encoding.
# LifeTime: Duration, EndAction. Buffer: AttributeCapType, StatType,
# ModificationType, Value, SoftCapValue, Modifier, IncreaseByStacks,
# ValueByStacks, Priority, ModificationId.Id.
LIFETIME = Struct("<fi")
MODIFIER = Struct("<iBBfff?fii")


@dataclass(frozen=True)
class Lifetime:
    duration: float
    end_action: int

    def encode(self):
        return LIFETIME.pack(self.duration, self.end_action)


@dataclass(frozen=True)
class Modifier:
    cap: int
    stat: int
    operation: int
    value: float
    soft_cap: float
    multiplier: float
    by_stacks: bool
    stack_value: float
    priority: int
    modification_id: int

    def encode(self):
        return MODIFIER.pack(self.cap, self.stat, self.operation, self.value,
                             self.soft_cap, self.multiplier, self.by_stacks,
                             self.stack_value, self.priority, self.modification_id)


@dataclass
class Root:
    lifetime: Lifetime
    modifiers: list[Modifier]

    def clone(self):
        return Root(self.lifetime, self.modifiers.copy())

    def readback(self):
        return self.lifetime.encode() + b"".join(row.encode() for row in self.modifiers)


def stock_fixture():
    # Representative input, not a byte dump. The id below is a fixture value.
    return Root(Lifetime(3.0, 2), [Modifier(1, 59, 5, 0.25, 0, 1, False, 0, 0, 0)])


def apply_client(payload, clone, *, reverse=False):
    if len(payload) != LIFETIME.size + 2 * MODIFIER.size:
        raise ValueError("expected one lifetime and two complete modifier elements")
    clone.lifetime = Lifetime(*LIFETIME.unpack_from(payload))
    rows = [Modifier(*fields) for fields in MODIFIER.iter_unpack(payload[LIFETIME.size:])]
    clone.modifiers[:] = reversed(rows) if reverse else rows


def ready(clone, expected_digest):
    return len(clone.modifiers) == 2 and sha256(clone.readback()).digest() == expected_digest


def verify():
    server_stock, client_stock = stock_fixture(), stock_fixture()
    before = (server_stock.readback(), client_stock.readback())
    server_clone = server_stock.clone()
    server_clone.lifetime = replace(server_clone.lifetime, duration=4.5)
    inherited, = server_clone.modifiers
    server_clone.modifiers[:] = [replace(inherited, value=0.125), replace(inherited, value=0.5)]
    payload = server_clone.readback()
    expected_digest = sha256(payload).digest()
    for reverse in (False, True):
        client_clone = client_stock.clone()
        apply_client(payload, client_clone, reverse=reverse)
        assert ready(client_clone, expected_digest) == (not reverse)
        assert client_clone.lifetime == Lifetime(4.5, 2)
        expected_values = [0.5, 0.125] if reverse else [0.125, 0.5]
        assert [row.value for row in client_clone.modifiers] == expected_values
        assert (server_stock.readback(), client_stock.readback()) == before
    print("PASS: ordered readback ready; reversed readback refused; both stock fixtures unchanged")


if __name__ == "__main__":
    verify()
