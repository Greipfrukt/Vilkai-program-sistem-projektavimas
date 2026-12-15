from typing import Annotated

from django.conf import settings
from fastapi import Cookie, Query, Request, Response, status

from ...contracts.schemas import (
    AuthTokensOut,
    LoginResultOut,
    MeOut,
    RegisteredOut,
    TagAvailableOut,
    me_out,
    registered_out,
)
from ...services.auth import REFRESH_TTL, Session
from .. import requests as rq
from ..deps import AppContainer, CurrentUser
from ..routing import router

api = router("Auth and users")
COOKIE = "refresh_token"
COOKIE_PATH = "/api/v1/auth"
RefreshCookie = Annotated[str | None, Cookie(alias=COOKIE)]


def _set_cookie(response: Response, session: Session) -> None:
    response.set_cookie(COOKIE, session.refresh_token, max_age=int(REFRESH_TTL.total_seconds()), path=COOKIE_PATH,
                        httponly=True, samesite="strict", secure=settings.TEAMSPACE["COOKIE_SECURE"])


def _tokens(session: Session) -> dict:
    return {"access_token": session.access_token, "refresh_token": session.refresh_token,
            "access_token_expires_at": session.access_token_expires_at}


def _login_result(response: Response, session: Session) -> LoginResultOut:
    _set_cookie(response, session)
    return LoginResultOut(**_tokens(session), user=me_out(session.user))


@api.post("/auth/register", status_code=status.HTTP_201_CREATED, response_model=RegisteredOut)
def register(body: rq.RegisterIn, c: AppContainer) -> RegisteredOut:
    user = c.auth.register(body.email, body.tag, body.display_name, body.password)
    return RegisteredOut(user=registered_out(user))


@api.post("/auth/verify-email", response_model=LoginResultOut)
def verify_email(body: rq.TokenIn, response: Response, c: AppContainer) -> LoginResultOut:
    return _login_result(response, c.auth.verify_email(body.token))


@api.post("/auth/resend-verification", status_code=status.HTTP_204_NO_CONTENT)
def resend_verification(body: rq.EmailIn, c: AppContainer) -> None:
    c.auth.resend_verification(body.email)


@api.post("/auth/login", response_model=LoginResultOut)
def login(body: rq.LoginIn, request: Request, response: Response, c: AppContainer) -> LoginResultOut:
    client = request.client.host if request.client else None
    return _login_result(response, c.auth.login(body.email, body.password, client))


@api.post("/auth/refresh", response_model=AuthTokensOut)
def refresh(body: rq.RefreshIn, response: Response, c: AppContainer,
            cookie: RefreshCookie = None) -> AuthTokensOut:
    session = c.auth.refresh(body.refresh_token or cookie)
    _set_cookie(response, session)
    return AuthTokensOut(**_tokens(session))


@api.post("/auth/logout", status_code=status.HTTP_204_NO_CONTENT)
def logout(body: rq.LogoutIn, user: CurrentUser, response: Response, c: AppContainer,
           cookie: RefreshCookie = None) -> Response:
    c.auth.logout(user.id, body.refresh_token or cookie)
    response.status_code = status.HTTP_204_NO_CONTENT
    response.delete_cookie(COOKIE, path=COOKIE_PATH)
    return response


@api.get("/users/tag-available", response_model=TagAvailableOut)
def tag_available(tag: Annotated[str, Query()], c: AppContainer) -> TagAvailableOut:
    return TagAvailableOut(available=c.auth.tag_available(tag))


@api.get("/users/me", response_model=MeOut)
def me(user: CurrentUser) -> MeOut:
    return me_out(user)


@api.patch("/users/me", response_model=MeOut)
def update_me(body: rq.ProfileIn, user: CurrentUser, c: AppContainer) -> MeOut:
    return me_out(c.profile.update(user, body.model_dump(exclude_unset=True)))


@api.patch("/users/me/preferences", response_model=MeOut)
def update_preferences(body: rq.PreferencesIn, user: CurrentUser, c: AppContainer) -> MeOut:
    return me_out(c.profile.update_preferences(user, body.model_dump(exclude_unset=True)))
