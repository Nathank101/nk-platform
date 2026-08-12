import { NextRequest, NextResponse } from "next/server";
import { allowedDevelopmentSubjects, DEVELOPMENT_SESSION_COOKIE, developmentAuthenticationEnabled } from "@/lib/auth";
import { isTrustedPortalOrigin } from "@/lib/trusted-origins";

export async function POST(request: NextRequest) {
  if (!developmentAuthenticationEnabled()) return new NextResponse("Not found", { status: 404 });

  if (!isTrustedPortalOrigin(request.headers.get("origin"))) {
    return new NextResponse("Invalid origin", { status: 403 });
  }

  const form = await request.formData();
  const subject = form.get("subject");
  if (typeof subject !== "string" || !allowedDevelopmentSubjects().includes(subject)) {
    return new NextResponse("Invalid development identity", { status: 400 });
  }

  const response = new NextResponse(null, {
    status: 303,
    headers: { Location: "/overview" },
  });
  response.cookies.set(DEVELOPMENT_SESSION_COOKIE, subject, {
    httpOnly: true,
    sameSite: "lax",
    secure: false,
    path: "/",
    maxAge: 8 * 60 * 60,
  });
  return response;
}
