import { NextRequest, NextResponse } from "next/server";
import { DEVELOPMENT_SESSION_COOKIE } from "@/lib/auth";
import { isTrustedPortalOrigin } from "@/lib/trusted-origins";

export async function POST(request: NextRequest) {
  if (!isTrustedPortalOrigin(request.headers.get("origin"))) {
    return new NextResponse("Invalid origin", { status: 403 });
  }

  const response = new NextResponse(null, {
    status: 303,
    headers: { Location: "/sign-in" },
  });
  response.cookies.set(DEVELOPMENT_SESSION_COOKIE, "", {
    httpOnly: true,
    sameSite: "lax",
    secure: process.env.NODE_ENV === "production",
    path: "/",
    expires: new Date(0),
  });
  return response;
}
