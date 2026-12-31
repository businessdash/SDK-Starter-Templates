defmodule BdStarterWeb.NotFoundTest do
  @moduledoc "An address this site doesn't have, and prices as text."
  use ExUnit.Case, async: true

  import Phoenix.ConnTest

  alias BdStarterWeb.Money

  @endpoint BdStarterWeb.Endpoint

  test "an unknown address gets a page with the site's header" do
    for path <- ["/no-such-page", "/no/such/page", "/services/roofing/nowhere"] do
      page = build_conn() |> get(path) |> html_response(404)
      assert page =~ "<h1>Page not found</h1>"
      assert page =~ "site-header"
    end
  end

  test "prices have commas" do
    assert Money.cents(123_456_780) == "$1,234,567.80"
    assert Money.cents(99_900) == "$999.00"
    assert Money.amount("1234.5") == "$1,234.50"
    assert Money.amount(1234.5, "EUR") == "EUR 1,234.50"
  end
end
