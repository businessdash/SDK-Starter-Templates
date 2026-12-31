defmodule BdStarterWeb.PostForms do
  @moduledoc """
  A post cut at its forms: `splitPostForms` from the JavaScript SDK, for HTML
  that `BdStarterWeb.PostHtml.safe/1` rebuilt (so it's well nested, with
  double quotes).

  A form in a post is only a marker, `<div class="bd-form-embed bd-form--SLUG">`
  with a link in it. One inside a quote or a list stays the link it is there.
  """

  @void ~w(br hr img input source wbr)

  @doc ~S"""
  The pieces in order: `%{"kind" => "html", "html" => …}` and
  `%{"kind" => "form", "slug" => …, "name" => …, "url" => …}`.
  """
  def split(html) when is_binary(html) do
    state = %{parts: [], from: 0, depth: 0, open: nil}

    state =
      ~r/<(\/?)([a-z][a-z0-9]*)((?:[^>"]|"[^"]*")*)>/
      |> Regex.scan(html, return: :index)
      |> Enum.reduce(state, fn [{at, length} | groups], state ->
        [slash, name, attributes] = Enum.map(groups, fn {i, n} -> binary_part(html, i, n) end)

        cond do
          name in @void ->
            state

          slash == "" ->
            open =
              if state.depth == 0 and name == "div",
                do: %{start: at, inner: at + length, attributes: attributes},
                else: state.open

            %{state | depth: state.depth + 1, open: open}

          true ->
            close(%{state | depth: max(0, state.depth - 1)}, html, at, length)
        end
      end)

    state.parts
    |> push(binary_part(html, state.from, byte_size(html) - state.from))
    |> Enum.reverse()
  end

  defp close(%{depth: 0, open: %{} = open} = state, html, at, length) do
    case read(open.attributes, binary_part(html, open.inner, at - open.inner)) do
      nil ->
        %{state | open: nil}

      form ->
        before = binary_part(html, state.from, open.start - state.from)
        %{state | parts: [form | push(state.parts, before)], from: at + length, open: nil}
    end
  end

  defp close(state, _html, _at, _length), do: state

  defp push(parts, piece) do
    if String.trim(piece) == "", do: parts, else: [%{"kind" => "html", "html" => piece} | parts]
  end

  defp read(attributes, inner) do
    classes = attributes |> attribute("class") |> String.split()
    slug = Enum.find_value(classes, "", &slug/1)

    if "bd-form-embed" in classes and slug != "" do
      url =
        case Regex.run(~r/<a\b((?:[^>"]|"[^"]*")*)>/, inner) do
          [_, link] -> attribute(link, "href")
          _ -> ""
        end

      name =
        inner
        |> String.replace(~r/<[^>]*>/, "")
        |> decode()
        |> String.replace(~r/\s+/u, " ")
        |> String.trim()

      %{
        "kind" => "form",
        "slug" => slug,
        "name" => name,
        "url" => if(url =~ ~r/^https?:\/\//i, do: url)
      }
    end
  end

  defp slug("bd-form--" <> slug) do
    URI.decode(slug)
  rescue
    ArgumentError -> nil
  end

  defp slug(_class), do: nil

  defp attribute(attributes, name) do
    case Regex.run(~r/(?:^|\s)#{name}="([^"]*)"/, attributes) do
      [_, value] -> decode(value)
      _ -> ""
    end
  end

  # The entities `PostHtml.safe/1` writes, and the common ones it keeps.
  defp decode(value) do
    Enum.reduce(
      [
        {"&nbsp;", " "},
        {"&lt;", "<"},
        {"&gt;", ">"},
        {"&quot;", "\""},
        {"&#39;", "'"},
        {"&apos;", "'"},
        {"&amp;", "&"}
      ],
      value,
      fn {entity, character}, text -> String.replace(text, entity, character) end
    )
  end
end
