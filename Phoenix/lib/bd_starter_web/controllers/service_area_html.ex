defmodule BdStarterWeb.ServiceAreaHTML do
  @moduledoc false
  use BdStarterWeb, :html

  alias BdStarterWeb.PostHtml

  embed_templates "service_area_html/*"

  # "saint-paul" as "Saint Paul".
  defp readable(slug),
    do: slug |> String.split(~r/[-_ ]+/, trim: true) |> Enum.map_join(" ", &String.capitalize/1)

  defp written(%{"html" => html}) when is_binary(html), do: html
  defp written(%{"body" => html}) when is_binary(html), do: html
  defp written(_), do: nil

  defp items(%{"body" => %{"items" => items}}) when is_list(items), do: items
  defp items(_), do: []
end
