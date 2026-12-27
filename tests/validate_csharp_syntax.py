#!/usr/bin/env python3
"""Parse C# syntax with tree-sitter; this is not a C# compiler or API check."""
from pathlib import Path
import sys

from tree_sitter import Language, Parser
import tree_sitter_c_sharp

ROOT = Path(__file__).resolve().parents[1]


def main() -> int:
    parser = Parser(Language(tree_sitter_c_sharp.language()))
    failures = []
    files = sorted((ROOT / "src").rglob("*.cs"))
    for path in files:
        if "submodules" in path.parts or "obj" in path.parts or "bin" in path.parts:
            continue
        try:
            tree = parser.parse(path.read_bytes())
        except Exception as error:
            failures.append((path, str(error)))
            continue
        if tree.root_node.has_error:
            errors = []
            stack = [tree.root_node]
            while stack:
                node = stack.pop()
                if node.type == "ERROR" or node.is_missing:
                    errors.append(f"{node.type}@{node.start_point.row + 1}:{node.start_point.column + 1}")
                stack.extend(node.children)
            failures.append((path, ", ".join(errors[:8])))
        stack = [tree.root_node]
        while stack:
            node = stack.pop()
            if node.type in {"declaration_expression", "throw_expression", "tuple_type", "local_function_statement"}:
                failures.append((path, f"C#7+ construct {node.type}@{node.start_point.row + 1}"))
            stack.extend(node.children)
    if failures:
        for path, error in failures:
            print(f"FAIL: {path.relative_to(ROOT)}: {error}", file=sys.stderr)
        return 1
    print(f"PASS: tree-sitter parsed {len(files)} C# files without syntax errors or C#7+ declaration/throw/tuple/local-function constructs.")
    print("NOT RUN: C# semantic compilation, WinRT API resolution, XAML binding, or .NET Native/AOT.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
