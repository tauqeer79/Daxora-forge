BEGIN READ ONLY;
WITH expected AS (
  SELECT ticket_id, gallery_id, amount_aed FROM exhibitqa.admission
), loaded AS (
  SELECT "Ticket_ID", "Gallery_ID", "Amount_AED" FROM exhibitqa_analytics."Fact_AdmissionTicket"
), delta AS (
  (TABLE expected EXCEPT ALL TABLE loaded) UNION ALL (TABLE loaded EXCEPT ALL TABLE expected)
), labels AS (
  SELECT gallery_id, trim(gallery_name) FROM exhibitqa.gallery
), actual_labels AS (
  SELECT "Gallery_ID","Gallery_Name" FROM exhibitqa_analytics."Dim_Gallery"
), label_delta AS (
  (TABLE labels EXCEPT ALL TABLE actual_labels) UNION ALL (TABLE actual_labels EXCEPT ALL TABLE labels)
)
SELECT json_build_object(
  'sourceTickets',(SELECT count(*) FROM expected),
  'targetTickets',(SELECT count(*) FROM loaded),
  'sourceAmount',(SELECT sum(amount_aed) FROM expected),
  'joinedAmount',sum(f."Amount_AED"), 'joinedRows',count(*),
  'distinctTickets',count(DISTINCT f."Ticket_ID"), 'orphans',count(*) FILTER(WHERE g."Gallery_ID" IS NULL),
  'rowDifferences',(SELECT count(*) FROM delta),'labelDifferences',(SELECT count(*) FROM label_delta),
  'activeVersions',(SELECT count(*) FROM exhibitqa_analytics.daxora_warehouse_publications_v1 WHERE is_active),
  'storedVersions',(SELECT count(*) FROM exhibitqa_analytics.daxora_warehouse_publications_v1),
  'editedPipelineRows',(SELECT count(*) FROM exhibitqa_edit."GalleryCheck")
)
FROM exhibitqa_analytics."Fact_AdmissionTicket" f LEFT JOIN exhibitqa_analytics."Dim_Gallery" g USING("Gallery_ID");
COMMIT;
