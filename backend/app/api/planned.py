"""Placeholder stubs for Days 5-6 endpoints (reporting and SQLite history)."""

from fastapi import APIRouter, HTTPException, status

planned_router = APIRouter(tags=["Planned (Days 2-6)"])


def _not_implemented(detail: str) -> HTTPException:
    return HTTPException(status_code=status.HTTP_501_NOT_IMPLEMENTED, detail=detail)


@planned_router.post("/report")
def report_stub() -> None:
    raise _not_implemented("Engineering report generation endpoint scheduled for Day 5.")


@planned_router.get("/history")
def get_history_stub() -> None:
    raise _not_implemented("Design history listing endpoint scheduled for Day 5.")


@planned_router.post("/history")
def create_history_stub() -> None:
    raise _not_implemented("Design history persistence endpoint scheduled for Day 5.")
