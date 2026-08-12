import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { EmptyState } from "./empty-state";

describe("EmptyState", () => {
  it("renders an accessible explanation", () => {
    render(<EmptyState title="No customer access" detail="An active membership is required." />);
    expect(screen.getByRole("heading", { name: "No customer access" })).toBeInTheDocument();
    expect(screen.getByText("An active membership is required.")).toBeInTheDocument();
  });
});
