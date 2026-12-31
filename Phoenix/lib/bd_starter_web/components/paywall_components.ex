defmodule BdStarterWeb.PaywallComponents do
  @moduledoc false
  use Phoenix.Component

  @doc """
  Part of a page for customers with a plan. `access` is `Bd.paywall(conn, "pro")`:

      <.paywall access={@access}>What they paid for</.paywall>

  Anyone else gets a short note with a link to sign in or to the plans, or your
  own words in `<:blocked>`. What's inside isn't sent to them.
  """
  attr :access, :map, required: true
  slot :inner_block, required: true
  slot :blocked

  def paywall(assigns) do
    ~H"""
    <%= cond do %>
      <% @access.allowed -> %>
        {render_slot(@inner_block)}
      <% @blocked != [] -> %>
        {render_slot(@blocked, @access)}
      <% true -> %>
        <.paywall_notice access={@access} />
    <% end %>
    """
  end

  attr :access, :map, required: true

  def paywall_notice(assigns) do
    {title, body, action} =
      case assigns.access.reason do
        :sign_in ->
          {"Sign in to see this", "This is for customers with a plan. Sign in to check yours.",
           "Sign in"}

        :upgrade ->
          {"This is part of a paid plan", "Choose a plan to open it.", "See plans"}

        _ ->
          {"We couldn't check your plan", "Please try again in a minute.", nil}
      end

    assigns = assign(assigns, title: title, body: body, action: action)

    ~H"""
    <section class="bd-paywall">
      <h2>{@title}</h2>
      <p>{@body}</p>
      <p :if={@action}><a class="button bd-paywall__action" href={@access.href}>{@action}</a></p>
    </section>
    """
  end

  @doc "The page shown when BusinessDash couldn't say whether they have a plan."
  def unavailable(assigns), do: ~H"<.paywall_notice access={@access} />"
end
