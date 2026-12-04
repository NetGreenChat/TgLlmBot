```sql
-- ============================================================
-- Схема интернет-магазина
-- ============================================================

-- Удаление объектов (порядок важен из-за FK)
DROP TRIGGER IF EXISTS trg_update_product_updated_at;
DROP TRIGGER IF EXISTS trg_check_stock;
DROP TRIGGER IF EXISTS trg_set_order_total;
DROP TABLE IF EXISTS order_items;
DROP TABLE IF EXISTS orders;
DROP TABLE IF EXISTS cart_items;
DROP TABLE IF EXISTS carts;
DROP TABLE IF EXISTS reviews;
DROP TABLE IF EXISTS product_images;
DROP TABLE IF EXISTS product_tags;
DROP TABLE IF EXISTS tags;
DROP TABLE IF EXISTS product_variants;
DROP TABLE IF EXISTS products;
DROP TABLE IF EXISTS categories;
DROP TABLE IF EXISTS inventory;
DROP TABLE IF EXISTS wishlists;
DROP TABLE IF EXISTS addresses;
DROP TABLE IF EXISTS users;
DROP TABLE IF EXISTS suppliers;

-- ----------------------------------------------------------
-- 1. Поставщики
-- ----------------------------------------------------------
CREATE TABLE suppliers (
    supplier_id   SERIAL PRIMARY KEY,
    name          VARCHAR(200)  NOT NULL,
    email         VARCHAR(255)  UNIQUE,
    phone         VARCHAR(50),
    address       TEXT,
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

-- ----------------------------------------------------------
-- 2. Пользователи
-- ----------------------------------------------------------
CREATE TABLE users (
    user_id       SERIAL PRIMARY KEY,
    email         VARCHAR(255)  NOT NULL UNIQUE,
    password_hash VARCHAR(255)  NOT NULL,
    first_name    VARCHAR(100)  NOT NULL,
    last_name     VARCHAR(100)  NOT NULL,
    phone         VARCHAR(50),
    is_active     BOOLEAN       NOT NULL DEFAULT TRUE,
    role          VARCHAR(20)   NOT NULL DEFAULT 'customer'
                  CHECK (role IN ('customer','admin','moderator')),
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    updated_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

-- ----------------------------------------------------------
-- 3. Адреса доставки
-- ----------------------------------------------------------
CREATE TABLE addresses (
    address_id    SERIAL PRIMARY KEY,
    user_id       INT           NOT NULL REFERENCES users(user_id) ON DELETE CASCADE,
    label         VARCHAR(100),
    country       VARCHAR(100)  NOT NULL DEFAULT 'RU',
    city          VARCHAR(100)  NOT NULL,
    street        VARCHAR(255)  NOT NULL,
    building      VARCHAR(20),
    apartment     VARCHAR(20),
    zip_code      VARCHAR(20),
    is_default    BOOLEAN       NOT NULL DEFAULT FALSE
);

CREATE INDEX idx_addresses_user ON addresses(user_id);

-- ----------------------------------------------------------
-- 4. Категории (self-referencing)
-- ----------------------------------------------------------
CREATE TABLE categories (
    category_id   SERIAL PRIMARY KEY,
    parent_id     INT           REFERENCES categories(category_id) ON DELETE SET NULL,
    name          VARCHAR(200)  NOT NULL,
    slug          VARCHAR(200)  NOT NULL UNIQUE,
    sort_order    INT           NOT NULL DEFAULT 0
);

CREATE INDEX idx_categories_parent ON categories(parent_id);

-- ----------------------------------------------------------
-- 5. Склад / остатки
-- ----------------------------------------------------------
CREATE TABLE inventory (
    inventory_id  SERIAL PRIMARY KEY,
    supplier_id   INT           REFERENCES suppliers(supplier_id) ON DELETE SET NULL,
    warehouse     VARCHAR(100)  NOT NULL DEFAULT 'main',
    quantity      INT           NOT NULL DEFAULT 0 CHECK (quantity >= 0),
    updated_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

-- ----------------------------------------------------------
-- 6. Товары
-- ----------------------------------------------------------
CREATE TABLE products (
    product_id    SERIAL PRIMARY KEY,
    category_id   INT           REFERENCES categories(category_id) ON DELETE SET NULL,
    inventory_id  INT           REFERENCES inventory(inventory_id)  ON DELETE SET NULL,
    name          VARCHAR(300)  NOT NULL,
    slug          VARCHAR(300)  NOT NULL UNIQUE,
    description   TEXT,
    price         NUMERIC(12,2) NOT NULL CHECK (price >= 0),
    is_published  BOOLEAN       NOT NULL DEFAULT FALSE,
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    updated_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

CREATE INDEX idx_products_category  ON products(category_id);
CREATE INDEX idx_products_price     ON products(price);
CREATE INDEX idx_products_published ON products(is_published);

-- ----------------------------------------------------------
-- 7. Варианты товара (размер, цвет)
-- ----------------------------------------------------------
CREATE TABLE product_variants (
    variant_id    SERIAL PRIMARY KEY,
    product_id    INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    sku           VARCHAR(100)  NOT NULL UNIQUE,
    size          VARCHAR(50),
    color         VARCHAR(50),
    price_override NUMERIC(12,2),
    stock_qty     INT           NOT NULL DEFAULT 0 CHECK (stock_qty >= 0)
);

CREATE INDEX idx_variants_product ON product_variants(product_id);

-- ----------------------------------------------------------
-- 8. Теги и связь с товарами
-- ----------------------------------------------------------
CREATE TABLE tags (
    tag_id        SERIAL PRIMARY KEY,
    name          VARCHAR(100)  NOT NULL UNIQUE
);

CREATE TABLE product_tags (
    product_id    INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    tag_id        INT           NOT NULL REFERENCES tags(tag_id)        ON DELETE CASCADE,
    PRIMARY KEY (product_id, tag_id)
);

-- ----------------------------------------------------------
-- 9. Изображения товаров
-- ----------------------------------------------------------
CREATE TABLE product_images (
    image_id      SERIAL PRIMARY KEY,
    product_id    INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    url           VARCHAR(500)  NOT NULL,
    alt_text      VARCHAR(300),
    is_primary    BOOLEAN       NOT NULL DEFAULT FALSE,
    sort_order    INT           NOT NULL DEFAULT 0
);

CREATE INDEX idx_images_product ON product_images(product_id);

-- ----------------------------------------------------------
-- 10. Отзывы
-- ----------------------------------------------------------
CREATE TABLE reviews (
    review_id     SERIAL PRIMARY KEY,
    product_id    INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    user_id       INT           NOT NULL REFERENCES users(user_id)       ON DELETE CASCADE,
    rating        SMALLINT      NOT NULL CHECK (rating BETWEEN 1 AND 5),
    title         VARCHAR(300),
    body          TEXT,
    is_approved   BOOLEAN       NOT NULL DEFAULT FALSE,
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    UNIQUE (product_id, user_id)
);

CREATE INDEX idx_reviews_product ON reviews(product_id);

-- ----------------------------------------------------------
-- 11. Корзина
-- ----------------------------------------------------------
CREATE TABLE carts (
    cart_id       SERIAL PRIMARY KEY,
    user_id       INT           REFERENCES users(user_id) ON DELETE CASCADE,
    session_id    VARCHAR(100),
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

CREATE TABLE cart_items (
    cart_item_id  SERIAL PRIMARY KEY,
    cart_id       INT           NOT NULL REFERENCES carts(cart_id)               ON DELETE CASCADE,
    variant_id    INT           NOT NULL REFERENCES product_variants(variant_id) ON DELETE CASCADE,
    quantity      INT           NOT NULL DEFAULT 1 CHECK (quantity > 0)
);

CREATE INDEX idx_cart_items_cart ON cart_items(cart_id);

-- ----------------------------------------------------------
-- 12. Заказы
-- ----------------------------------------------------------
CREATE TABLE orders (
    order_id      SERIAL PRIMARY KEY,
    user_id       INT           NOT NULL REFERENCES users(user_id),
    address_id    INT           REFERENCES addresses(address_id) ON DELETE SET NULL,
    status        VARCHAR(30)   NOT NULL DEFAULT 'pending'
                  CHECK (status IN ('pending','paid','shipped','delivered','cancelled')),
    total_amount  NUMERIC(14,2) NOT NULL DEFAULT 0,
    comment       TEXT,
    created_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    updated_at    TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

CREATE INDEX idx_orders_user   ON orders(user_id);
CREATE INDEX idx_orders_status ON orders(status);

CREATE TABLE order_items (
    order_item_id SERIAL PRIMARY KEY,
    order_id      INT           NOT NULL REFERENCES orders(order_id)             ON DELETE CASCADE,
    variant_id    INT           NOT NULL REFERENCES product_variants(variant_id),
    quantity      INT           NOT NULL CHECK (quantity > 0),
    unit_price    NUMERIC(12,2) NOT NULL CHECK (unit_price >= 0)
);

CREATE INDEX idx_order_items_order ON order_items(order_id);

-- ----------------------------------------------------------
-- 13. Желаемые товары
-- ----------------------------------------------------------
CREATE TABLE wishlists (
    wishlist_id   SERIAL PRIMARY KEY,
    user_id       INT           NOT NULL REFERENCES users(user_id)       ON DELETE CASCADE,
    product_id    INT           NOT NULL REFERENCES products(product_id) ON DELETE CASCADE,
    added_at      TIMESTAMPTZ   NOT NULL DEFAULT NOW(),
    UNIQUE (user_id, product_id)
);

-- ==========================================================
-- ТРИГГЕРЫ
-- ==========================================================

-- Автообновление updated_at у products
CREATE OR REPLACE FUNCTION fn_set_updated_at()
RETURNS TRIGGER AS $$
BEGIN
    NEW.updated_at := NOW();
    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_update_product_updated_at
    BEFORE UPDATE ON products
    FOR EACH ROW EXECUTE FUNCTION fn_set_updated_at();

CREATE TRIGGER trg_update_order_updated_at
    BEFORE UPDATE ON orders
    FOR EACH ROW EXECUTE FUNCTION fn_set_updated_at();

-- Проверка остатков при размещении заказа
CREATE OR REPLACE FUNCTION fn_check_stock()
RETURNS TRIGGER AS $$
DECLARE
    v_stock INT;
BEGIN
    SELECT stock_qty INTO v_stock
    FROM product_variants
    WHERE variant_id = NEW.variant_id
    FOR UPDATE;

    IF v_stock < NEW.quantity THEN
        RAISE EXCEPTION 'Недостаточно товара на складе (variant_id=%, доступно=%, запрошено=%)',
            NEW.variant_id, v_stock, NEW.quantity;
    END IF;

    UPDATE product_variants
    SET stock_qty = stock_qty - NEW.quantity
    WHERE variant_id = NEW.variant_id;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_check_stock
    AFTER INSERT ON order_items
    FOR EACH ROW EXECUTE FUNCTION fn_check_stock();

-- Пересчёт total_amount в заказе
CREATE OR REPLACE FUNCTION fn_set_order_total()
RETURNS TRIGGER AS $$
BEGIN
    UPDATE orders
    SET total_amount = (
        SELECT COALESCE(SUM(quantity * unit_price), 0)
        FROM order_items
        WHERE order_id = NEW.order_id
    )
    WHERE order_id = NEW.order_id;

    RETURN NEW;
END;
$$ LANGUAGE plpgsql;

CREATE TRIGGER trg_set_order_total
    AFTER INSERT ON order_items
    FOR EACH ROW EXECUTE FUNCTION fn_set_order_total();

-- ==========================================================
-- ТЕСТОВЫЕ ДАННЫЕ
-- ==========================================================

INSERT INTO suppliers (name, email, phone, address) VALUES
    ('ООО "Рога и Копыта"',  'sales@rogikaupita.ru',   '+7-495-100-20-30', 'Москва, ул. Ленина, 1'),
    ('TechWorld Ltd',         'info@techworld.com',     '+7-495-200-30-40', 'Москва, пр. Мира, 15'),
    ('BookHouse',             'orders@bookhouse.ru',    '+7-812-300-40-50', 'СПб, Невский пр., 100');

INSERT INTO users (email, password_hash, first_name, last_name, phone, role) VALUES
    ('alice@mail.ru',   '$2b$10$hash_a', 'Алиса',  'Петрова',   '+7-900-111-22-33', 'customer'),
    ('bob@gmail.com',   '$2b$10$hash_b', 'Борис',   'Сидоров',   '+7-900-444-55-66', 'customer'),
    ('admin@shop.ru',   '$2b$10$hash_c', 'Админ',   'Админов',   '+7-900-777-88-99', 'admin');

INSERT INTO addresses (user_id, label, city, street, building, apartment, zip_code, is_default) VALUES
    (1, 'Дом',    'Москва',     'ул. Пушкина',  '10', '42', '101000', TRUE),
    (1, 'Офис',   'Москва',     'ул. Тверская','5',  '12', '125000', FALSE),
    (2, 'Дом',    'Санкт-Петербург', 'Невский пр.', '200', '7', '191186', TRUE);

INSERT INTO categories (parent_id, name, slug, sort_order) VALUES
    (NULL, 'Электроника',    'electronics',    1),
    (1,    'Смартфоны',      'smartphones',    1),
    (1,    'Ноутбуки',       'laptops',        2),
    (NULL, 'Книги',          'books',          2),
    (4,    'Фантастика',     'sci-fi',         1),
    (NULL, 'Одежда',         'clothing',       3);

INSERT INTO inventory (supplier_id, warehouse, quantity) VALUES
    (2, 'main', 500),
    (2, 'main', 200),
    (1, 'main', 80),
    (3, 'main', 300);

INSERT INTO products (category_id, inventory_id, name, slug, description, price, is_published) VALUES
    (2, 1, 'Смартфон X1 Pro',      'smartphone-x1-pro',      'Флагманский смартфон 2024',  74990.00,  TRUE),
    (2, 2, 'Смартфон X1 Lite',     'smartphone-x1-lite',     'Бюджетная модель',           24990.00,  TRUE),
    (3, 1, 'Ноутбук UltraBook 15', 'ultrabook-15',           'Лёгкий ноутбук для работы',  89990.00,  TRUE),
    (5, 4, 'Пикник на обочине',    'picnic-on-the-roadside', 'Стругацкие, классика ЖКИ',   590.00,    TRUE),
    (6, 3, 'Футболка Basic Black', 'tshirt-basic-black',     '100% хлопок, чёрная',        1490.00,   TRUE);

INSERT INTO product_variants (product_id, sku, size, color, price_override, stock_qty) VALUES
    (1, 'SX1P-BK-128', '128GB', 'Чёрный',   NULL,    50),
    (1, 'SX1P-WH-256', '256GB', 'Белый',    79990.00, 30),
    (2, 'SX1L-BL-64',  '64GB',  'Синий',    NULL,     100),
    (3, 'UB15-SV',     NULL,    'Серебро',  NULL,     20),
    (4, 'BK-PNR',      NULL,    NULL,       NULL,     300),
    (5, 'TBB-M',       'M',     'Чёрный',   NULL,     40),
    (5, 'TBB-L',       'L',     'Чёрный',   NULL,     30),
    (5, 'TBB-XL',      'XL',    'Чёрный',   1590.00,  10);

INSERT INTO tags (name) VALUES ('хит'), ('новинка'), ('скидка'), ('выбор редакции');
INSERT INTO product_tags (product_id, tag_id) VALUES (1,1),(1,2),(3,4),(4,1);

INSERT INTO product_images (product_id, url, alt_text, is_primary, sort_order) VALUES
    (1, '/img/sx1pro_black.jpg',  'Смартфон X1 Pro чёрный',  TRUE,  0),
    (1, '/img/sx1pro_back.jpg',   'Смартфон X1 Pro задняя панель', FALSE, 1),
    (4, '/img/picnic_cover.jpg',  'Обложка Пикник на обочине', TRUE, 0);

INSERT INTO reviews (product_id, user_id, rating, title, body, is_approved) VALUES
    (1, 1, 5, 'Отличный телефон', 'Камера — огонь, батарея держит день', TRUE),
    (1, 2, 4, 'Хорош, но дорог',  'За свои деньги норм, но есть дешевле', TRUE),
    (4, 2, 5, 'Классика',         'Перечитываю каждый год',              TRUE);

INSERT INTO carts (user_id, session_id) VALUES (1, NULL), (NULL, 'sess_abc123');
INSERT INTO cart_items (cart_id, variant_id, quantity) VALUES (1, 1, 1), (1, 5, 2);

INSERT INTO orders (user_id, address_id, status, comment) VALUES (1, 1, 'paid', 'Позвонить за час');
INSERT INTO order_items (order_id, variant_id, quantity, unit_price) VALUES
    (1, 1, 1, 74990.00),
    (1, 5, 1, 590.00);

INSERT INTO wishlists (user_id, product_id) VALUES (1, 3), (2, 1);
```

**Пояснение.** Скрипт создаёт полную схему интернет-магазина на PostgreSQL:

- **15 таблиц** — пользователи, адреса, поставщики, категории (иерархические через `parent_id`, товары, варианты с SKU, теги, изображения, отзывы, корзина, заказы, вишлисты.
- **Индексы** по часто запрашиваемым колонкам (`user_id`, `category_id`, `status`, `price`).
- **3 триггера**: автообновление `updated_at`, списание остатков при добавлении позиции в заказ (с проверкой доступности через `FOR UPDATE`), автоматический пересчёт `total_amount`.
- **Тестовые данные** покрывают все таблицы и связаны между собой FK-связями — можно сразу выполнять запросы и проверять работу триггеров.