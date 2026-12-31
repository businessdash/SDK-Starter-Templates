defmodule BdStarterWeb.BrandComponents do
  @moduledoc "The business's own logo, and a picture with text wrapped around it."
  use Phoenix.Component

  # Which logos stand in for one that isn't set, nearest first.
  @order %{
    "app" => ~w(orgIcon faviconUrl companyLogoUrl logoUrl),
    "company" => ~w(companyLogoUrl logoUrl orgIcon),
    "website" => ~w(logoUrl companyLogoUrl orgIcon)
  }

  @doc """
  The business's logo, changed from the dashboard with no deploy: it's read
  through the cache, so a new one shows within `BD_CACHE_TTL` seconds.

      <.bd_logo kind="company">Your Business</.bd_logo>

  `app` is the square one (Settings → Organization), `company` the company
  profile's, `website` this site's. What's inside shows until there's a logo.
  """
  attr :kind, :string, default: "company", values: ~w(app company website)
  attr :height, :integer, default: 32
  attr :class, :string, default: "bd-logo"
  attr :branding, :map, default: nil, doc: "already read; the cached one otherwise"
  slot :inner_block

  def bd_logo(assigns) do
    branding = assigns.branding || BdStarter.Bd.branding()

    assigns =
      assign(assigns, src: logo_url(branding, assigns.kind), alt: logo_name(branding))

    ~H"""
    <img :if={@src} class={@class} src={@src} alt={@alt} height={@height} />
    <%= if !@src do %>
      {render_slot(@inner_block)}
    <% end %>
    """
  end

  @doc "Where a logo is, or nil. Only https: a logo shouldn't be changeable on the way."
  def logo_url(branding, kind) do
    @order
    |> Map.get(kind, @order["company"])
    |> Enum.map(&branding[&1])
    |> Enum.find(&(is_binary(&1) and Regex.match?(~r{^https://[^/\s]+}i, &1)))
  end

  @doc "The business's name, for screen readers."
  def logo_name(branding),
    do:
      Enum.find(
        [branding["orgName"], branding["siteName"], "Logo"],
        &(is_binary(&1) and &1 != "")
      )

  @doc """
  A picture with text wrapped around it.

      <.bd_wrapped_image src="/oven.jpg" alt="Our oven" size="half" side="right">
        <p>We bake from four in the morning…</p>
      </.bd_wrapped_image>

  In a column narrower than 34rem, such as a phone, the picture is full width
  and the text goes under it.
  """
  attr :src, :string, required: true
  attr :alt, :string, required: true
  attr :size, :string, default: "half", values: ~w(quarter third half two-thirds three-quarters full)
  attr :side, :string, default: "right", values: ~w(left right center)
  attr :rest, :global
  slot :inner_block

  def bd_wrapped_image(assigns) do
    assigns = assign(assigns, css: wrapped_image_css(assigns.size, assigns.side))

    ~H"""
    <div class="bd-wrapped-image" style="display:flow-root">
      <img src={@src} alt={@alt} loading="lazy" style={@css} {@rest} />
      {render_slot(@inner_block)}
    </div>
    """
  end

  @wrapped_image "display:block;height:auto;max-width:100%"
  @wrapped_shares %{
    "quarter" => "25%",
    "third" => "33.333%",
    "two-thirds" => "66.666%",
    "three-quarters" => "75%"
  }
  @wrapped_gap "clamp(0px, (100% - 34rem) * 9999, 1.75rem)"

  defp wrapped_image_css("full", _side), do: @wrapped_image <> ";width:100%;margin:0 0 1.25rem"

  defp wrapped_image_css(size, side) do
    width = Map.get(@wrapped_shares, size, "50%")

    placed =
      case side do
        "center" -> "margin:0 auto 1.25rem"
        "left" -> "float:left;margin:0 #{@wrapped_gap} 1.25rem 0"
        _ -> "float:right;margin:0 0 1.25rem #{@wrapped_gap}"
      end

    "#{@wrapped_image};width:clamp(#{width}, (34rem - 100%) * 9999, 100%);#{placed}"
  end
end
