import { spawnSync } from 'node:child_process'

// The monitoring scenario starts with an installed gateway. Provision its antecedent
// records atomically in the disposable database; the installation E2E covers the UI workflow.
export function seedMonitoringRental(farmId, ownerId, adminId, gatewayId) {
  const conn = process.env.TEST_POSTGRES_CONNECTION ?? ''
  const match = /^Host=127\.0\.0\.1;Port=(\d+);Database=postgres;Username=auth_test;Password=([^;]+)(?:;Include Error Detail=false)?;?$/i.exec(conn)
  if (!match || process.env.E2E_API_URL !== 'http://127.0.0.1:5189' || ![farmId, ownerId, adminId, gatewayId].every(id => Number.isSafeInteger(id) && id > 0)) {
    throw new Error('The rental fixture requires the disposable loopback database and numeric asset IDs.')
  }
  const sql = `
    BEGIN;
    INSERT INTO consultations (customer_name,phone,farm_location,service_need,content,farm_id,owner_id,engineer_id,created_at,status)
      VALUES ('Monitoring fixture','0901234567','Field','Monitoring','Approved rental',:farm,:owner,:admin,now(),'COMPLETED') RETURNING id AS consultation \\gset
    INSERT INTO farm_surveys (consultation_id,engineer_id,farm_location,farm_name,monitoring_needs,revision,created_at)
      VALUES (:consultation,:admin,'Field','Orchard','Monitoring',1,now()) RETURNING id AS survey \\gset
    INSERT INTO survey_zones (survey_id,name,installation_location) VALUES (:survey,'Orchard','Dock') RETURNING id AS zone \\gset
    INSERT INTO device_proposals (consultation_id,survey_id,revision,created_by_user_id,rental_months,requested_installation_at,status,created_at)
      VALUES (:consultation,:survey,1,:admin,1,now(),'SUBMITTED',now()) RETURNING id AS proposal \\gset
    INSERT INTO proposal_lines (proposal_id,survey_zone_id,device_type,quantity,installation_location)
      VALUES (:proposal,:zone,'Gateway',1,'Dock') RETURNING id AS line \\gset
    INSERT INTO installation_requests (farm_id,owner_id,proposal_id,status,submitted_at,submitted_by_user_id)
      VALUES (:farm,:owner,:proposal,'APPROVED',now(),:admin) RETURNING id AS request \\gset
    INSERT INTO installation_jobs (installation_request_id,technician_id,scheduled_at,scheduled_end_at,status,revision,created_at)
      VALUES (:request,:admin,now()-interval '2 hours',now()-interval '1 hour','APPROVED',1,now()) RETURNING id AS job \\gset
    INSERT INTO installation_device_allocations (allocated_at,allocated_by_user_id,code,job_id,name,proposal_line_id,gateway_id)
      VALUES (now(),:admin,'MONITOR-GATEWAY',:job,'Monitoring gateway',:line,:gateway) RETURNING id AS allocation \\gset
    INSERT INTO rental_contracts (installation_job_id,farm_id,owner_id,start_at,end_at,status,revision,created_at)
      VALUES (:job,:farm,:owner,now()-interval '1 day',now()+interval '1 month','ACTIVE',1,now()) RETURNING id AS contract \\gset
    INSERT INTO rental_device_assignments (contract_id,installation_allocation_id,gateway_id,code,name,installation_location)
      VALUES (:contract,:allocation,:gateway,'MONITOR-GATEWAY','Monitoring gateway','Dock');
    COMMIT;
  `
  const result = spawnSync(process.env.E2E_PSQL || 'psql', ['-X', '-w', '-h', '127.0.0.1', '-p', match[1], '-U', 'auth_test', '-d', 'postgres',
    '-v', 'ON_ERROR_STOP=1', '-v', `farm=${farmId}`, '-v', `owner=${ownerId}`, '-v', `admin=${adminId}`, '-v', `gateway=${gatewayId}`],
  { input: sql, env: { ...process.env, PGPASSWORD: match[2] }, encoding: 'utf8', windowsHide: true })
  if (result.error || result.status !== 0) throw new Error(`Disposable monitoring rental setup failed: ${result.error?.code ?? result.stderr}`)
}
