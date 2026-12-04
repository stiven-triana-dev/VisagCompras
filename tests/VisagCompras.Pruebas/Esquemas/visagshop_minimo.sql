CREATE TABLE public.sizes (
  id   SERIAL      PRIMARY KEY,
  name VARCHAR(25) NOT NULL UNIQUE
);

CREATE TABLE public.products (
  id    VARCHAR(10)  PRIMARY KEY CHECK (id ~ '^p[0-9]{3,}$'),
  name  VARCHAR(120) NOT NULL CHECK (char_length(name) >= 3),
  price INTEGER      NULL CHECK (price >= 0)
);

CREATE TABLE public.product_sizes (
  product_id VARCHAR(10) NOT NULL REFERENCES public.products(id) ON UPDATE CASCADE ON DELETE CASCADE,
  size_id    INTEGER     NOT NULL REFERENCES public.sizes(id)    ON UPDATE CASCADE ON DELETE RESTRICT,
  position   SMALLINT    NOT NULL DEFAULT 0,
  PRIMARY KEY (product_id, size_id)
);
