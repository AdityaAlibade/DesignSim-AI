"""Placeholder stubs for endpoints scheduled for Days 2-6."""

from fastapi import APIRouter, HTTPException, status

planned_router = APIRouter(tags=["Planned (Days 2-6)"])

_PLANNED_ENDPOINTS = [
    ("POST", "/generate/image", "Sketch-to-CAD endpoint scheduled for Day 3."),
    ("POST", "/clarify", "Clarification follow-up endpoint scheduled for Day 3."),
    ("POST", "/modify", "Conversational CAD editing endpoint scheduled for Day 4."),
    ("POST", "/analyze", "Engineering calculation endpoint scheduled for Day 4."),
    ("POST", "/report", "Engineering report generation endpoint scheduled for Day 5."),
    ("GET", "/history", "Design history listing endpoint scheduled for Day 5."),
    ("POST", "/history", "Design history persistence endpoint scheduled for Day 5."),
]


def _not_implemented(detail: str) -> HTTPException:
    return HTTPException(status_code=status.HTTP_501_NOT_IMPLEMENTED, detail=detail)


@planned_router.post("/generate/image")
def generate_from_image_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[0][2])


@planned_router.post("/clarify")
def clarify_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[1][2])


@planned_router.post("/modify")
def modify_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[2][2])


@planned_router.post("/analyze")
def analyze_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[3][2])


@planned_router.post("/report")
def report_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[4][2])


@planned_router.get("/history")
def get_history_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[5][2])


@planned_router.post("/history")
def create_history_stub() -> None:
    raise _not_implemented(_PLANNED_ENDPOINTS[6][2])

