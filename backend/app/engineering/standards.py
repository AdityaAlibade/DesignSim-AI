"""Versioned reference mechanical standards registry (ISO metric threads & nominal reference dimensions)."""

from __future__ import annotations

from dataclasses import dataclass
import math
import re
from typing import Any

STANDARDS_REGISTRY_VERSION = "2026.1-ref"

# ISO 261 / ISO 262 metric coarse pitch table (mm), explicitly scoped as nominal reference only.
ISO_METRIC_COARSE_PITCH_MM: dict[float, float] = {
    3.0: 0.5,
    4.0: 0.7,
    5.0: 0.8,
    6.0: 1.0,
    8.0: 1.25,
    10.0: 1.5,
    12.0: 1.75,
    14.0: 2.0,
    16.0: 2.0,
    20.0: 2.5,
    24.0: 3.0,
}

# ISO 4017 / ISO 4032 nominal reference hexagon sizes (across flats s, bolt head height k, nut thickness m).
ISO_HEX_NOMINAL_REFERENCE_MM: dict[float, dict[str, float]] = {
    3.0: {"across_flats": 5.5, "head_height": 2.0, "nut_thickness": 2.4},
    4.0: {"across_flats": 7.0, "head_height": 2.8, "nut_thickness": 3.2},
    5.0: {"across_flats": 8.0, "head_height": 3.5, "nut_thickness": 4.7},
    6.0: {"across_flats": 10.0, "head_height": 4.0, "nut_thickness": 5.2},
    8.0: {"across_flats": 13.0, "head_height": 5.3, "nut_thickness": 6.8},
    10.0: {"across_flats": 16.0, "head_height": 6.4, "nut_thickness": 8.4},
    12.0: {"across_flats": 18.0, "head_height": 7.5, "nut_thickness": 10.8},
    16.0: {"across_flats": 24.0, "head_height": 10.0, "nut_thickness": 14.8},
    20.0: {"across_flats": 30.0, "head_height": 12.5, "nut_thickness": 18.0},
    24.0: {"across_flats": 36.0, "head_height": 15.0, "nut_thickness": 21.5},
}

# ISO 4762 nominal socket-head cap screw reference dimensions (d_k, k, s_socket, t_min_socket).
ISO_SOCKET_HEAD_REFERENCE_MM: dict[float, dict[str, float]] = {
    4.0: {"head_diameter": 7.0, "head_height": 4.0, "socket_across_flats": 3.0, "socket_depth": 2.0},
    5.0: {"head_diameter": 8.5, "head_height": 5.0, "socket_across_flats": 4.0, "socket_depth": 2.5},
    6.0: {"head_diameter": 10.0, "head_height": 6.0, "socket_across_flats": 5.0, "socket_depth": 3.0},
    8.0: {"head_diameter": 13.0, "head_height": 8.0, "socket_across_flats": 6.0, "socket_depth": 4.0},
    10.0: {"head_diameter": 16.0, "head_height": 10.0, "socket_across_flats": 8.0, "socket_depth": 5.0},
    12.0: {"head_diameter": 18.0, "head_height": 12.0, "socket_across_flats": 10.0, "socket_depth": 6.0},
}

# ISO 7089 nominal flat washer reference dimensions (inner hole clearance d1, outer d2, thickness h).
ISO_PLAIN_WASHER_REFERENCE_MM: dict[float, dict[str, float]] = {
    4.0: {"inner_diameter": 4.3, "outer_diameter": 9.0, "thickness": 0.8},
    5.0: {"inner_diameter": 5.3, "outer_diameter": 10.0, "thickness": 1.0},
    6.0: {"inner_diameter": 6.4, "outer_diameter": 12.0, "thickness": 1.6},
    8.0: {"inner_diameter": 8.4, "outer_diameter": 16.0, "thickness": 1.6},
    10.0: {"inner_diameter": 10.5, "outer_diameter": 20.0, "thickness": 2.0},
    12.0: {"inner_diameter": 13.0, "outer_diameter": 24.0, "thickness": 2.5},
    16.0: {"inner_diameter": 17.0, "outer_diameter": 30.0, "thickness": 3.0},
    20.0: {"inner_diameter": 21.0, "outer_diameter": 37.0, "thickness": 3.0},
}

_METRIC_DESIG_RE = re.compile(
    r"\bM(\d+(?:\.\d+)?)(?:\s*[x×\*]\s*(\d+(?:\.\d+)?))?\b",
    re.IGNORECASE,
)


@dataclass(frozen=True)
class MetricThreadProfile:
    """ISO 68-1 60-degree nominal metric thread geometry (un-toleranced geometry model)."""

    designation: str
    nominal_diameter_mm: float
    pitch_mm: float
    major_diameter_mm: float
    pitch_diameter_mm: float
    minor_diameter_mm: float
    external_root_diameter_mm: float
    fundamental_triangle_height_mm: float
    thread_depth_mm: float
    profile_standard: str = "ISO_68_1_nominal"


@dataclass(frozen=True)
class StandardDesignationLookup:
    recognized: bool
    designation: str | None = None
    nominal_diameter_mm: float | None = None
    pitch_mm: float | None = None
    hex_ref: dict[str, float] | None = None
    socket_ref: dict[str, float] | None = None
    washer_ref: dict[str, float] | None = None
    standard_id: str | None = None
    edition: str = STANDARDS_REGISTRY_VERSION
    is_supported: bool = False
    error: str | None = None


def parse_metric_designation(text: str) -> tuple[str, float, float | None] | None:
    """Extract an explicit metric designation such as M10, M12, M10 x 1.5, or M12 x 1.25."""
    match = _METRIC_DESIG_RE.search(text or "")
    if not match:
        return None
    d = float(match.group(1))
    p = float(match.group(2)) if match.group(2) is not None else None
    canon = f"M{d:g}" if p is None else f"M{d:g}x{p:g}"
    return canon, d, p


def lookup_metric_standard(designation: str) -> StandardDesignationLookup:
    """Resolve an ISO metric thread/fastener designation from the versioned registry cleanly."""
    parsed = parse_metric_designation(designation)
    if parsed is None:
        return StandardDesignationLookup(
            recognized=False,
            is_supported=False,
            error=f"Unsupported or unrecognized standard designation '{designation}'. Supported: ISO metric coarse/fine M3–M24.",
        )

    canon, d, explicit_p = parsed
    coarse_p = ISO_METRIC_COARSE_PITCH_MM.get(d)
    if coarse_p is None and explicit_p is None:
        return StandardDesignationLookup(
            recognized=True,
            designation=canon,
            nominal_diameter_mm=d,
            is_supported=False,
            error=(
                f"Metric size '{canon}' does not have an explicit coarse pitch entry in registry {STANDARDS_REGISTRY_VERSION}. "
                "Please specify nominal diameter and pitch explicitly."
            ),
        )

    pitch = explicit_p if explicit_p is not None else float(coarse_p)
    if pitch <= 0.0 or pitch >= d * 0.45:
        return StandardDesignationLookup(
            recognized=True,
            designation=canon,
            nominal_diameter_mm=d,
            pitch_mm=pitch,
            is_supported=False,
            error=f"Pitch {pitch} mm is invalid for nominal diameter {d} mm.",
        )

    return StandardDesignationLookup(
        recognized=True,
        designation=canon,
        nominal_diameter_mm=d,
        pitch_mm=pitch,
        hex_ref=ISO_HEX_NOMINAL_REFERENCE_MM.get(d),
        socket_ref=ISO_SOCKET_HEAD_REFERENCE_MM.get(d),
        washer_ref=ISO_PLAIN_WASHER_REFERENCE_MM.get(d),
        standard_id="ISO_261_nominal_reference",
        edition=STANDARDS_REGISTRY_VERSION,
        is_supported=True,
    )


def compute_iso_thread_profile(
    nominal_diameter_mm: float,
    pitch_mm: float,
    *,
    designation: str | None = None,
) -> MetricThreadProfile:
    """Derive documented ISO 68-1 60-degree nominal pitch/minor/root diameters (not tolerance-certified)."""
    H = (math.sqrt(3.0) / 2.0) * pitch_mm
    major = float(nominal_diameter_mm)
    pitch_d = major - (2.0 * 3.0 / 8.0) * H  # d - 0.64951905 * P
    minor_d = major - (2.0 * 5.0 / 8.0) * H  # d - 1.08253175 * P
    ext_root_d = major - (17.0 / 12.0) * H   # d - 1.226869 * P
    depth = (major - ext_root_d) / 2.0
    label = designation or f"M{nominal_diameter_mm:g}x{pitch_mm:g}"
    return MetricThreadProfile(
        designation=label,
        nominal_diameter_mm=round(nominal_diameter_mm, 6),
        pitch_mm=round(pitch_mm, 6),
        major_diameter_mm=round(major, 6),
        pitch_diameter_mm=round(pitch_d, 6),
        minor_diameter_mm=round(minor_d, 6),
        external_root_diameter_mm=round(ext_root_d, 6),
        fundamental_triangle_height_mm=round(H, 6),
        thread_depth_mm=round(depth, 6),
    )


def list_supported_standards_metadata() -> dict[str, Any]:
    """Expose supported standards registry summary without fabricating missing sizes."""
    return {
        "registry_version": STANDARDS_REGISTRY_VERSION,
        "thread_profile": "ISO 68-1 (60-degree nominal geometry; not tolerance/manufacturing certified)",
        "supported_metric_coarse_sizes_mm": sorted(ISO_METRIC_COARSE_PITCH_MM.keys()),
        "families": [
            "ISO 261 / ISO 262 nominal metric coarse & explicit-pitch threads (M3–M24)",
            "ISO 4017 / ISO 4032 nominal hex head/nut reference dimensions",
            "ISO 4762 nominal socket-head cap screw reference dimensions (M4–M12)",
            "ISO 7089 nominal plain washer reference dimensions (M4–M20)",
        ],
    }
