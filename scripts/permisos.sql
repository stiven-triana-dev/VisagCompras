CREATE ROLE visagcompras_app LOGIN PASSWORD :'clave';
GRANT visagcompras_app TO CURRENT_USER;

GRANT CONNECT ON DATABASE :"base" TO visagcompras_app;

CREATE SCHEMA IF NOT EXISTS compras;
ALTER SCHEMA compras OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.proveedores OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.ordenes OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.lineas_orden OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.usuarios OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.recepciones OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.lineas_recepcion OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras.sesiones OWNER TO visagcompras_app;
ALTER TABLE IF EXISTS compras."__historial_migraciones" OWNER TO visagcompras_app;

GRANT USAGE ON SCHEMA public TO visagcompras_app;
GRANT SELECT ON public.products, public.sizes, public.product_sizes TO visagcompras_app;

GRANT USAGE ON SCHEMA inventario TO visagcompras_app;
GRANT SELECT, INSERT, UPDATE ON inventario.existencias TO visagcompras_app;
GRANT INSERT ON inventario.movimientos TO visagcompras_app;
GRANT USAGE ON SEQUENCE inventario.existencias_id_seq, inventario.movimientos_id_seq TO visagcompras_app;
