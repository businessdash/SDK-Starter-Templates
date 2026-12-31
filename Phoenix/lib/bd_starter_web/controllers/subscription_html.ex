defmodule BdStarterWeb.SubscriptionHTML do
  @moduledoc false
  use BdStarterWeb, :html

  embed_templates "subscription_html/*"

  attr :plan, :map, required: true
  attr :period, :string, required: true
  attr :sample, :boolean, required: true

  @doc "One plan, with a button for each way to pay."
  def plan_card(assigns) do
    ~H"""
    <li class={["plan-card", @plan.is_featured && "plan-card--featured"]}>
      <img :if={@plan.image_url} src={@plan.image_url} alt="" loading="lazy" />
      <div class="plan-card__head">
        <h2>{@plan.name}</h2>
        <span :if={@plan.is_featured} class="plan-tag plan-tag--featured">Recommended</span>
      </div>
      <p :if={@plan.tagline} class="muted">{@plan.tagline}</p>
      <p :if={@plan.price} class="plan-card__price">
        <strong>{@plan.price.amount}</strong>{@plan.price.per}
      </p>
      <p :if={@plan.price && @plan.price.promotion}>{@plan.price.promotion}</p>
      <p :if={@plan.per_person} class="muted">{@plan.per_person}</p>
      <p :if={@plan.trial}>{@plan.trial}</p>
      <p :if={@plan.description}>{@plan.description}</p>
      <ul :if={@plan.features != []} class="plan-card__features">
        <li :for={feature <- @plan.features}>
          {feature.text} <span :if={feature.coming_soon} class="plan-tag">Coming soon</span>
        </li>
      </ul>

      <div :if={@sample} class="plan-card__buy">
        <button type="button" disabled>Sample plan</button>
        <p :for={price <- @plan.other_prices}>{price.label}: {price.amount}{price.per}</p>
      </div>
      <form
        :if={!@sample && @plan.price}
        class="plan-card__buy"
        method="post"
        action={~p"/subscriptions/#{@plan.id}/checkout"}
      >
        <input type="hidden" name="_csrf_token" value={get_csrf_token()} />
        <input type="hidden" name="billing" value={@period} />
        <button name="choice" value={@plan.price.id}>Choose {@plan.name}</button>
        <.bonuses price={@plan.price} />
        <div :for={price <- @plan.other_prices} class="plan-card__other">
          <p>{price.label}: <strong>{price.amount}</strong>{price.per}</p>
          <p :if={price.promotion} class="muted">{price.promotion}</p>
          <button class="plan-quiet" name="choice" value={price.id}>
            Choose {price.label}<span class="plans-unseen"> for {@plan.name}</span>
          </button>
          <.bonuses price={price} />
        </div>
        <details>
          <summary>Have a coupon code?</summary>
          <label>
            Coupon code <input type="text" name="couponCode" autocomplete="off" maxlength="80" />
          </label>
        </details>
      </form>
    </li>
    """
  end

  attr :price, :map, required: true

  # `choice` is a price id, or "price id|bonus price id", so a bonus only goes
  # with the price that offers it.
  defp bonuses(assigns) do
    ~H"""
    <button
      :for={bonus <- @price.bonuses}
      class="plan-quiet"
      name="choice"
      value={"#{@price.id}|#{bonus["priceId"]}"}
    >
      Choose {@price.label} with {months(bonus["freeMonths"])} of {bonus["planName"]} free
    </button>
    """
  end

  defp months(1), do: "1 month"
  defp months(n), do: "#{n} months"
end
