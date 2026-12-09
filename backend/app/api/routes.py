"""Aggregated API router combining Day 1 modular endpoints."""

from fastapi import APIRouter

from app.api.analyze import router as analyze_router
from app.api.features import router as features_router
from app.api.generate import router as generate_router
from app.api.health import router as health_router
from app.api.history import router as history_router
from app.api.validate import router as validate_router

router = APIRouter()
router.include_router(health_router)
router.include_router(generate_router)
router.include_router(features_router)
router.include_router(validate_router)
router.include_router(analyze_router)
router.include_router(history_router)
