defmodule BdStarterWeb do
  @moduledoc """
  Entrypoint for the web layer — controllers, HTML views, LiveViews, router.

      use BdStarterWeb, :controller
      use BdStarterWeb, :html
  """

  def static_paths,
    do:
      ~w(assets fonts images favicon.ico bd-sign-in.css forms.css shop bd-pages.css bd-shop.css bd-blog.css bd-reviews.css bd-plans.css)

  def router do
    quote do
      use Phoenix.Router, helpers: false

      import Plug.Conn
      import Phoenix.Controller
      import Phoenix.LiveView.Router
    end
  end

  def controller do
    quote do
      use Phoenix.Controller, formats: [:html, :json], layouts: [html: BdStarterWeb.Layouts]

      import Plug.Conn

      unquote(verified_routes())
    end
  end

  def html do
    quote do
      use Phoenix.Component

      import Phoenix.Controller, only: [get_csrf_token: 0]

      unquote(html_helpers())
    end
  end

  def live_view do
    quote do
      use Phoenix.LiveView, layout: {BdStarterWeb.Layouts, :app}

      unquote(html_helpers())
    end
  end

  defp html_helpers do
    quote do
      # phoenix_html 4 dropped `use Phoenix.HTML`; `raw/1` and friends come from the import.
      import Phoenix.HTML

      import BdStarterWeb.BrandComponents
      import BdStarterWeb.Bundle
      import BdStarterWeb.Money
      import BdStarterWeb.ShopComponents
      import BdStarterWeb.ProductComponents
      import BdStarterWeb.StoreComponents
      import BdStarterWeb.BlogComponents
      import BdStarterWeb.ReviewComponents
      import BdStarterWeb.PaywallComponents, only: [paywall: 1]

      alias Phoenix.LiveView.JS

      unquote(verified_routes())
    end
  end

  def verified_routes do
    quote do
      use Phoenix.VerifiedRoutes,
        endpoint: BdStarterWeb.Endpoint,
        router: BdStarterWeb.Router,
        statics: BdStarterWeb.static_paths()
    end
  end

  defmacro __using__(which) when is_atom(which) do
    apply(__MODULE__, which, [])
  end
end
