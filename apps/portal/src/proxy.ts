import { NextRequest, NextResponse } from "next/server";

const publicPaths = ["/sign-in", "/api/auth/dev/sign-in", "/api/auth/sign-out"];

export function proxy(request: NextRequest) {
  if (publicPaths.some((path) => request.nextUrl.pathname.startsWith(path))) {
    return NextResponse.next();
  }

  const developmentEnabled = process.env.NODE_ENV !== "production" && process.env.NK_DEV_AUTH_ENABLED === "true";
  const hasDevelopmentSession = developmentEnabled && request.cookies.has("nk_dev_subject");

  if (!hasDevelopmentSession) {
    return NextResponse.redirect(new URL("/sign-in", request.url));
  }

  return NextResponse.next();
}

export const config = {
  matcher: ["/((?!_next/static|_next/image|favicon.ico).*)"],
};
