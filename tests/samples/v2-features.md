# MDownPad v2 features

## Remote image

Remote images load only after you click **Load images** in the bar above the document.

![Markdown logo](https://raw.githubusercontent.com/github/explore/main/topics/markdown/markdown.png)

## Syntax highlighting

```csharp
public static int Fibonacci(int n) => n < 2 ? n : Fibonacci(n - 1) + Fibonacci(n - 2);
```

```python
def fibonacci(n: int) -> int:
    """Return the n-th Fibonacci number."""
    return n if n < 2 else fibonacci(n - 1) + fibonacci(n - 2)
```

```sh
for f in *.md; do
  echo "Checking $f"   # $HOME stays text
done
```

```yaml
name: mdownpad
features:
  - math
  - export
enabled: true
```

## Math

Inline: the identity $e^{i\pi} + 1 = 0$ is famous. Prose with dollars, like costs $5 and $10, stays text.

$$
\int_0^\infty e^{-x^2}\,dx = \frac{\sqrt{\pi}}{2}
$$

## Mermaid

```mermaid
flowchart LR
    A[Write Markdown] --> B{Preview}
    B -->|Export as HTML| C[Standalone file]
    B -->|Open in browser| D[Rendered diagram]
```
