"""The suite divided into parts, a CI job each: --part <i>/<n> runs the i-th
of n shares of the tests pytest collected, see "Running in parallel" in
README.md. Needs no platform."""

import pytest

from conftest import part_of, read_part


def test_every_test_is_in_exactly_one_part():
    tests = [
        f"tests/test_{f}.py::test_{t}" for f in "abcdefg" for t in range(ord(f) % 5 + 1)
    ]
    tests += [f"tests/test_look.py::test_page[{n}]" for n in range(13)]
    for parts in range(1, 7):
        shares = [part_of(tests, part, parts) for part in range(1, parts + 1)]
        assert sorted(t for share in shares for t in share) == sorted(tests)
        # As even as whole tests allow, and each in the order pytest collected.
        assert max(map(len, shares)) - min(map(len, shares)) <= 1
        assert [t for share in shares for t in share] == tests
    assert part_of(tests, 1, 1) == tests


def test_more_parts_than_tests_leaves_some_empty():
    shares = [part_of(["a", "b"], part, 4) for part in range(1, 5)]
    assert sorted(t for share in shares for t in share) == ["a", "b"]


def test_a_part_is_read_as_i_of_n():
    assert read_part("2/4") == (2, 4)
    assert read_part("1/1") == (1, 1)
    for bad in ["0/4", "5/4", "x", "2", "1/0", "/", "2/-4", ""]:
        with pytest.raises(ValueError):
            read_part(bad)
