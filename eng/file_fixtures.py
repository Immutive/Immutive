"""Filesystem fixtures shared by offline distribution tests."""
from contextlib import contextmanager
from unittest import SkipTest


@contextmanager
def temporary_symlink(link, target):
    try:
        link.symlink_to(target)
    except OSError as error:
        if getattr(error, "winerror", None) != 1314:
            raise
        raise SkipTest("Windows denied creation of a symbolic link (1314)") from error
    try:
        yield
    finally:
        link.unlink()
