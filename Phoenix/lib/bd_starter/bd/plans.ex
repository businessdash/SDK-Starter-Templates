defmodule BdStarter.Bd.Plans do
  @moduledoc """
  What the plans page shows: each plan's price for monthly or yearly, its other
  ways to pay, what it includes, and made-up plans until the first real one is
  published. The SDK's `planPage` in Elixir, checked against it by
  `test/plans_test.exs`.
  """

  alias BdStarter.Bd.{Cache, Client}
  alias BdStarter.Bd.Resources.Subscriptions

  @pro ["10 users", "Core features", "Advanced reports", "Priority support"]

  # {id, name, tagline, description, trial days, features, [{price id, label, interval, cents}]}
  @samples [
    {"starter", "Starter", "For trying things out",
     "The essentials for one person getting set up.", nil,
     ["1 user", "Core features", "Email support"],
     [{"starter-month", "Monthly", "month", 1900}, {"starter-year", "Annual", "year", 19_000}]},
    {"pro", "Pro", "For growing teams", "More room, more people and faster help.", 14, @pro,
     [{"pro-month", "Monthly", "month", 4900}, {"pro-year", "Annual", "year", 49_000}]},
    {"lifetime", "Lifetime", "Pay once, keep it", "Everything in Pro with a single payment.", nil,
     @pro, [{"lifetime-once", "Lifetime", nil, 99_900}]}
  ]

  @symbols %{
    "USD" => "$",
    "EUR" => "€",
    "GBP" => "£",
    "CAD" => "CA$",
    "AUD" => "A$",
    "NZD" => "NZ$",
    "MXN" => "MX$",
    "JPY" => "¥"
  }

  @doc """
  The plans for sale. An empty list when none are published or the site has no
  keys yet; `:error` when BusinessDash didn't answer, which the page has to
  say: made-up prices must never stand in for real ones.
  """
  @spec published() :: {:ok, [map()]} | :error
  def published do
    case Client.new() do
      nil -> {:ok, []}
      client -> read(client)
    end
  end

  defp read(client) do
    ttl = Application.get_env(:bd_starter, :bd_cache_ttl, 300)

    # "No plans" isn't kept, so the first one published shows straight away.
    result =
      Cache.remember("subscriptions:plans", ["bd:subscriptions"], ttl, fn ->
        case Subscriptions.plans(client) do
          {:ok, %{"items" => []}} -> {:error, :none}
          {:ok, %{"items" => items}} when is_list(items) -> {:ok, items}
          {:ok, _} -> {:error, :unexpected_reply}
          error -> error
        end
      end)

    case result do
      {:ok, items} -> {:ok, items}
      {:error, :none} -> {:ok, []}
      {:error, _} -> :error
    end
  end

  @doc """
  The page for `published`. `period` can come straight from the address bar;
  anything but "year" is monthly.
  """
  @spec page([map()], term()) :: map()
  def page(published, period \\ nil) do
    sample? = published == []
    source = if sample?, do: samples(), else: published
    prices = Enum.flat_map(source, &(&1["prices"] || []))
    switches? = Enum.any?(prices, &every?(&1, "month")) and Enum.any?(prices, &every?(&1, "year"))
    period = if switches? and period == "year", do: "year", else: "month"
    plans = Enum.map(source, &plan(&1, period, switches?))

    %{
      plans: plans,
      is_sample: sample?,
      period: period,
      periods:
        if(switches?,
          do: [
            %{id: "month", label: "Monthly", selected: period == "month"},
            %{id: "year", label: "Yearly", selected: period == "year"}
          ],
          else: []
        ),
      comparison:
        for text <- plans |> Enum.flat_map(& &1.features) |> Enum.map(& &1.text) |> Enum.uniq() do
          %{
            text: text,
            included: Enum.map(plans, fn plan -> Enum.any?(plan.features, &(&1.text == text)) end)
          }
        end
    }
  end

  defp plan(plan, period, switches?) do
    prices = plan["prices"] || []

    shown =
      Enum.find(prices, &every?(&1, period)) || Enum.find(prices, &(&1["isDefault"] == true)) ||
        List.first(prices)

    others =
      Enum.reject(prices, fn price ->
        price == shown or (switches? and (every?(price, "month") or every?(price, "year")))
      end)

    %{
      id: plan["id"],
      name: plan["name"],
      tagline: plan["tagline"],
      description: plan["description"],
      image_url: plan["imageUrl"],
      is_featured: plan["isFeatured"] == true,
      trial: if(plan["trialDays"] not in [nil, 0], do: "#{plan["trialDays"]}-day free trial"),
      per_person: per_person(plan["perUnit"], shown),
      price: shown && price(shown),
      other_prices: Enum.map(others, &price/1),
      features: features(plan)
    }
  end

  defp per_person(unit, shown) when is_nil(unit) or is_nil(shown), do: nil

  defp per_person(unit, shown) do
    plus = if unit["basis"] == "added", do: "plus ", else: ""
    least = if (unit["minimum"] || 1) > 1, do: ", at least #{unit["minimum"]}", else: ""
    "#{plus}#{money(unit["amountCents"], shown["currency"])} per #{unit["name"]}#{least}"
  end

  # `bonuses`: free months of another plan this price comes with.
  defp price(price) do
    %{
      id: price["id"],
      label: price["label"],
      amount: money(price["amountCents"], price["currency"]),
      per: per(price),
      promotion: get_in(price, ["promotion", "description"]),
      bonuses: price["bonuses"] || []
    }
  end

  defp per(%{"kind" => "one_time"}), do: " once"

  defp per(%{"interval" => interval} = price) do
    case price["intervalCount"] || 1 do
      1 -> "/#{interval}"
      count -> "/#{count} #{interval}s"
    end
  end

  defp features(%{"features" => [_ | _] = features}),
    do: for(f <- features, do: %{text: f["text"], coming_soon: f["comingSoon"] == true})

  defp features(plan),
    do: for(text <- plan["highlights"] || [], do: %{text: text, coming_soon: false})

  defp every?(price, period),
    do:
      price["kind"] == "recurring" and price["interval"] == period and
        (price["intervalCount"] || 1) == 1

  defp money(cents, currency) do
    currency = String.upcase(currency || "USD")
    whole = cents |> div(100) |> Integer.to_string()
    whole = Regex.replace(~r/(?<=\d)(?=(\d{3})+$)/, whole, ",")
    rest = cents |> rem(100) |> Integer.to_string() |> String.pad_leading(2, "0")

    Map.get(@symbols, currency, currency <> "\u00A0") <>
      whole <> if(currency in ~w(JPY KRW VND CLP), do: "", else: "." <> rest)
  end

  defp samples do
    for {id, name, tagline, description, trial, features, prices} <- @samples do
      %{
        "id" => "sample-" <> id,
        "name" => name,
        "tagline" => tagline,
        "description" => description,
        "trialDays" => trial,
        "isFeatured" => id == "pro",
        "features" => Enum.map(features, &%{"text" => &1, "comingSoon" => false}),
        "prices" =>
          for {price_id, label, interval, cents} <- prices do
            %{
              "id" => "sample-" <> price_id,
              "label" => label,
              "kind" => if(interval, do: "recurring", else: "one_time"),
              "interval" => interval,
              "intervalCount" => 1,
              "amountCents" => cents,
              "currency" => "USD",
              "isDefault" => interval != "year"
            }
          end
      }
    end
  end
end
