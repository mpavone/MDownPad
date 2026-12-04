---
title: All elements
tags: [sample, preview]
---

# Heading 1

## Heading 2

### Heading 3

#### Heading 4

##### Heading 5

###### Heading 6

A paragraph with *emphasis*, **strong**, ***both***, ~~strikethrough~~, `inline code`,
H~2~O, x^2^, ++inserted++ and ==marked== text. Entities: &amp; &copy;.
This line ends with a hard break  
and continues on the next line. Inline <span>HTML</span> stays literal.

Links: [external](https://example.com), <https://example.org/auto>, www.example.net,
<mail@example.com>, [another file](other.md#section), [a heading](#heading-2),
[reference link][ref] and [unsupported](javascript:alert(1)).

[ref]: https://example.com/ref "Reference title"

- Bullet item
- Bullet with nested list
  - Second level
    - Third level
      - Fourth level
- Bullet with **inline** formatting

1. First
2. Second
   1. Nested ordered
   2. Another
3. Third

5. Starts at five
6. Six

- [ ] Open task
- [x] Done task

> A block quote with a paragraph.
>
> > A nested quote.
>
> - A list inside the quote

```csharp
var answer = 42;
Console.WriteLine(answer);
```

    indented code block
    second line

```mermaid
graph TD
  A --> B
```

| Left | Center | Right |
|:-----|:------:|------:|
| a    | b      | c     |
| `x`  | **y**  | [z](#heading-1) |

---

Local image: ![sample image](images/sample.png)

Remote image: ![remote image](https://example.com/remote.png)

Missing image: ![missing image](images/missing.png)

<div class="note">
  <p>An HTML block shown as literal source.</p>
</div>

Term one
:   Definition of term one.

Term two
:   First definition of term two.
:   Second definition of term two.

A claim with a footnote[^1] and another[^note].

[^1]: The first footnote.

[^note]: A named footnote with **formatting**.

    And a second paragraph.
