defmodule BdStarterWeb.Plugs.Paywall do
  @moduledoc """
  Keeps a controller or a route for customers with a plan:

      plug BdStarterWeb.Plugs.Paywall, "pro"   # the plan's key or id
      plug BdStarterWeb.Plugs.Paywall          # any plan

  Nothing after it runs for someone who can't see the page. Signed out, they go
  to sign in and come back; without the plan, they go to the plans page.
  """
  @behaviour Plug

  import Plug.Conn
  import Phoenix.Controller

  @impl true
  def init(name) when is_binary(name), do: name
  def init(_), do: nil

  @impl true
  def call(conn, name) do
    access = BdStarter.Bd.paywall(conn, name)

    conn =
      conn |> put_resp_header("cache-control", "no-store, private") |> assign(:access, access)

    cond do
      access.allowed -> conn
      conn.private[:phoenix_format] == "json" -> conn |> refuse(access) |> halt()
      access.reason == :unavailable -> conn |> unavailable() |> halt()
      true -> conn |> redirect(to: access.href) |> halt()
    end
  end

  defp refuse(conn, access) do
    status = %{sign_in: 401, upgrade: 403}[access.reason] || 503
    conn |> put_status(status) |> json(%{error: access.reason, href: access.href})
  end

  # Not to the plans page: they may already have paid.
  defp unavailable(conn) do
    conn
    |> put_status(503)
    |> put_layout(html: {BdStarterWeb.Layouts, :app})
    |> put_view(html: BdStarterWeb.PaywallComponents)
    |> render(:unavailable, page_title: "Please try again")
  end
end
