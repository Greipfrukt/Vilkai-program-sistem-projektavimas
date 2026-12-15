from django.db import connection
from fastapi import Response, status

from ..routing import router

api = router("Health")


@api.get("/health")
def health(response: Response) -> dict:
    """Public liveness check for load balancers, docker-compose and CI. Also checks the database connection."""
    try:
        with connection.cursor() as cursor:
            cursor.execute("SELECT 1")
            cursor.fetchone()
    except Exception:
        response.status_code = status.HTTP_503_SERVICE_UNAVAILABLE
        return {"status": "error", "database": "error"}
    return {"status": "ok", "database": "ok"}
