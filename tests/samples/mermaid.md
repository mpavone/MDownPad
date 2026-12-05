# Mermaid

Mermaid diagrams are shown as code with a caption in v1 (HTML export with rendered diagrams comes in v2).

```mermaid
graph TD
  A[Start] --> B{Is it Markdown?}
  B -- Yes --> C[Open in MDpad]
  B -- No --> D[Use another tool]
```

```mermaid
sequenceDiagram
  participant U as User
  participant M as MDpad
  U->>M: Open file
  M-->>U: Rendered preview
```
