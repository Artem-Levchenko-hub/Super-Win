"""Pack CPU masked-word or punctuation models. No pickle, downloads or training data."""
from hashlib import sha256
from pathlib import Path
import json
import re
import struct

import numpy as np

# cointegrated/rubert-tiny, MIT, revision 5441c5ea8026d4f6d7505ec004845409f1259fb1
def source(folder, name, expected):
    raw = (folder / name).read_bytes()
    if sha256(raw).hexdigest() != expected:
        raise ValueError(f"Unexpected source: {name}")
    return raw


def pack(folder, target, punctuation=False, large=False):
    if large:
        # RUPunct/RUPunct_big, only safetensors data from dc730df107c0dc791f799599d5e2ab7f1ba6103a.
        punctuation = True
        raw = source(folder, "model.safetensors",
                     "4652ec7a785e32b114e98cc9f6d588aafc3f2d4344d86a4ac849ebb72963ff79")
        vocab = source(folder, "vocab.txt",
                       "bbe5063cc3d7a314effd90e9c5099cf493b81f2b9552c155264e16eeab074237")
        words = vocab.decode().splitlines()
        keep = [i for i, w in enumerate(words)
                if i in (0, 100, 101, 102, 103) or re.fullmatch(r"(?:##)?[а-яё]+", w)]
        vocab = "".join(words[i] + "\n" for i in keep).encode()
    elif punctuation:
        # RUPunct/RUPunct_small, only safetensors data from e5ddbdc7a772a93792e907885ef2351fbce8550d.
        raw = source(folder, "model.safetensors",
                     "de86d4d515b0ed9e14bef7fbf6e1dc13bb76ef2e3a779933c8b70ddfe1393e74")
        vocab = source(folder, "vocab.txt",
                       "f056a69b097422652053bf87565c35543e5d81540ca4b7dddd28de4157a969e0")
        words = vocab.decode().splitlines()
        keep = [i for i, w in enumerate(words) if i < 5 or re.fullmatch(r"(?:##)?[а-яё]+", w)]
        vocab = "".join(words[i] + "\n" for i in keep).encode()
    else:
        raw = source(folder, "model.safetensors",
                     "69a21c123d486ce14f4d466a4a8966cd96c40d05e1fd961acd3e1373d1637e6a")
        vocab = source(folder, "vocab.txt",
                       "f23c30b6a1f1b21926ef659a07c1bfaddd2fce80fbfd388226c5c10a0b8d80be")
    start = 8 + int.from_bytes(raw[:8], "little")
    tensors = json.loads(raw[8:start])

    def tensor(name):
        entry = tensors[name]
        first, last = entry["data_offsets"]
        if entry["dtype"] != "F32":
            raise ValueError(name)
        return np.frombuffer(raw, "<f4", (last - first) // 4, start + first).reshape(entry["shape"])

    def matrix(name):
        weights = tensor(name)
        if punctuation and name == "bert.embeddings.word_embeddings.weight":
            weights = weights[keep]
        scales = np.maximum(np.max(np.abs(weights), axis=1), 1e-12) / np.float32(127)
        quantized = np.rint(weights / scales[:, None]).clip(-127, 127).astype("i1")
        out.write(scales.astype("<f4").tobytes())
        if large and name.startswith("bert.encoder."):
            # 16 output channels share each four-byte group of a quantized input.
            rows, cols = quantized.shape
            out.write(quantized.sum(axis=1).astype("<i4").tobytes())
            quantized = quantized.reshape(rows // 16, 16, cols // 4, 4).transpose(0, 2, 1, 3)
        out.write(quantized.tobytes())

    def layer(name):
        if name.endswith("LayerNorm"):
            out.write(tensor(name + ".weight").tobytes())
        else:
            matrix(name + ".weight")
        out.write(tensor(name + ".bias").tobytes())

    with target.open("wb") as out:
        out.write(b"PVL1" if large else b"PVP1" if punctuation else b"PVB1")
        out.write(struct.pack("<i", len(vocab)))
        out.write(vocab)
        matrix("bert.embeddings.word_embeddings.weight")
        if not punctuation:
            out.write(tensor("cls.predictions.bias").tobytes())
        position = tensor("bert.embeddings.position_embeddings.weight")[:64 if punctuation else 48]
        token_type = tensor("bert.embeddings.token_type_embeddings.weight")[0]
        out.write((position + token_type).astype("<f4").tobytes())
        layer("bert.embeddings.LayerNorm")
        for i in range(12 if large else 3):
            for part in ("attention.self.query", "attention.self.key", "attention.self.value",
                         "attention.output.dense", "attention.output.LayerNorm",
                         "intermediate.dense", "output.dense", "output.LayerNorm"):
                layer(f"bert.encoder.layer.{i}.{part}")
        if punctuation:
            layer("classifier")
        else:
            layer("cls.predictions.transform.dense")
            layer("cls.predictions.transform.LayerNorm")
    print(target.name, target.stat().st_size, sha256(target.read_bytes()).hexdigest())


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    variant = parser.add_mutually_exclusive_group()
    variant.add_argument("--punctuation", action="store_true")
    variant.add_argument("--large", type=Path, metavar="OUTPUT")
    args = parser.parse_args()
    if args.large:
        pack(args.folder, args.large, large=True)
        raise SystemExit(0)
    filename = "ru-punct.pvb" if args.punctuation else "ru-en.pvb"
    pack(args.folder, Path(__file__).resolve().parents[1] / "PravVyd/Resources" / filename, args.punctuation)
